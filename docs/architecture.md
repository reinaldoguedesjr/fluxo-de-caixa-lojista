# Arquitetura

Resumo visual do desenho. As justificativas estão nos [ADRs](adr/) e o detalhe completo no [SDD](SDD.md).

## Contexto e containers

```mermaid
flowchart LR
    C[Lojista / Cliente HTTP]

    subgraph MGMT["Management (gestão de lançamentos)"]
        MA[Management.Api<br/>POST/GET /api/entries<br/>Outbox Relay]
        MDB[(PostgreSQL<br/>cashflow_management)]
        MA --> MDB
    end

    subgraph MQ["RabbitMQ 4.x"]
        EX{{cashflow.events<br/>topic}}
        Q[[consolidation.entry-recorded<br/>quorum]]
        DLX{{cashflow.dlx}}
        DLQ[[consolidation.entry-recorded.dlq]]
        EX -- entry.recorded.v1 --> Q
        Q -. "rejected / delivery_limit" .-> DLX --> DLQ
    end

    subgraph CONS["Consolidation (saldo diário)"]
        CW[Consolidation.Worker<br/>consome e consolida]
        CA[Consolidation.Api<br/>GET /api/daily-balances]
        CDB[(PostgreSQL<br/>cashflow_consolidation)]
        CW --> CDB
        CA --> CDB
    end

    C -- registra --> MA
    C -- consulta --> CA
    MA -- "publica (confirms, mandatory)" --> EX
    Q -- "entrega (prefetch 16, ack manual)" --> CW
```

No ambiente de avaliação, cada caixa acima é um container do `docker-compose.yml`: os dois PostgreSQL são serviços separados ([ADR-0007](adr/ADR-0007-um-postgresql-por-contexto-no-compose.md)), para que parar um deles afete um lado só, e os três hosts saem do mesmo `Dockerfile` multi-stage. As demonstrações de falha do harness (`harness/scripts/demo-*`) param e religam exatamente um desses containers por vez e registram o comportamento observado em `harness/evidence/`.

## Camadas dentro de cada contexto

```mermaid
flowchart TB
    subgraph Hosts
        API[Api]
        WRK[Worker]
    end
    INF[Infrastructure<br/>Dapper, DbUp, RabbitMQ, health]
    APP[Application<br/>casos de uso, contratos, portas]
    DOM[Domain<br/>entidades, invariantes]
    API --> INF
    WRK --> INF
    API --> APP
    WRK --> APP
    INF --> APP
    APP --> DOM
```

Dependências apontam para dentro. Hosts não são camadas: compõem dependências e expõem o processo. Três projetos em `src/BuildingBlocks` são infraestrutura compartilhada pelos dois contextos, sem conhecer nenhum deles: `Hosting` (correlação, ProblemDetails, health, Serilog), usado só pelos hosts; `Messaging.RabbitMq` e `Persistence.Postgres`, usados pelas `Infrastructure` (ADR-0012). Verificado por testes de arquitetura em todo build.

## Fluxo de um lançamento

```mermaid
sequenceDiagram
    participant C as Cliente
    participant MA as Management.Api
    participant MDB as PG management
    participant R as Outbox Relay
    participant MQ as RabbitMQ
    participant W as Consolidation.Worker
    participant CDB as PG consolidation
    participant CA as Consolidation.Api

    C->>MA: POST /api/entries
    MA->>MDB: BEGIN; INSERT entries; INSERT outbox_messages; COMMIT
    MA-->>C: 201 Created
    R->>MDB: claim pendentes (SKIP LOCKED + lease)
    R->>MQ: publish entry.recorded.v1
    MQ-->>R: basic.ack
    R->>MDB: UPDATE published_at
    MQ->>W: deliver
    W->>CDB: BEGIN; INSERT processed_messages; UPSERT daily_balances; COMMIT
    W->>MQ: basic.ack
    C->>CA: GET /api/daily-balances/{date}
    CA->>CDB: SELECT dia + acumulado
    CA-->>C: 200
```

## Onde cada garantia mora

| Garantia | Mecanismo | Onde |
|---|---|---|
| Lançamento e evento nascem juntos ou não nascem | Outbox na mesma transação | `Management.Infrastructure` |
| Evento publicado só é marcado após o broker aceitar | Publisher confirms + `mandatory`; até 8 em voo por um pool de canais, nunca um canal partilhado | Relay, ADR-0014 |
| Gestão não depende da consolidação nem do broker | Nenhuma chamada síncrona; relay reconecta sozinho | ADR-0002, ADR-0004 |
| Mensagem duplicada não conta duas vezes | Inbox `processed_messages` + UPSERT na mesma transação | `Consolidation.Infrastructure` |
| Mensagem inválida não bloqueia a fila | Reject sem requeue → DLQ | Consumer |
| Banco de consolidação fora não gera DLQ | Nack com requeue, pausa do consumidor e probe fora do pool; retomada automática | `ConsumerCircuit`, `PostgresProbe` |
| Worker sem broker ou em pausa sai do rodízio sem reiniciar | `/health/ready` responde 503 enquanto não consome; `/health/live` segue 200 | `ConsumerHealthCheck` |
| Queda da conexão com handlers em voo não perde nem duplica | Ack só após o commit; ack perdido vira reentrega absorvida pela inbox | `EntryRecordedConsumer`, inbox |
| Bug em loop não trava a fila | `delivery-limit 10` via policy → DLQ | `definitions.json` |
| Ordem de chegada irrelevante | Consolidação é soma por dia; acumulado na consulta | ADR-0010 |
| Um lançamento é rastreável do POST ao saldo | `trace_parent` na Outbox, `traceparent` no cabeçalho AMQP, spans de publicação e consumo | ADR-0013, `AmqpHeaders` |
| Health check lento não trava a sonda | Prazo de 2 s por check; estourado, Unhealthy | `HealthCheckTimeoutExtensions` |
