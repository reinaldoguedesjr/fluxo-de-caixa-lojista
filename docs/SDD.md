# SDD: CashFlow Management & Daily Consolidation

**Software Design Document, versão 1.0, 2026-12-12.**
**Status:** aprovado em 2026-12-12. Andamento das etapas do plano em §13.
**Documentos relacionados:** [Proposta de mensageria v1.1](proposals/01-mensageria-rabbitmq.md), [ADR-0005](adr/ADR-0005-rabbitmq-client-direto.md), [guia de direcionamento](guia-direcionamento.md) (convertido do `.docx` original), enunciado (`desafio-desenvolvedor-software.pdf`, documento da empresa, não versionado).

---

## 1. Resumo do problema

Um lojista registra créditos e débitos ao longo do dia e precisa consultar o saldo consolidado por dia. O enunciado pede duas aplicações: uma para gestão de lançamentos e outra para fornecer o saldo diário consolidado. Requisitos obrigatórios: C#, testes automatizados, Clean Code, SOLID e Design Patterns, README com execução local e modo de funcionamento, repositório público no GitHub. Opcionais: diagramas, processamento assíncrono ou mensageria, containers.

Requisitos não funcionais, com a interpretação adotada:

| RNF | Texto do enunciado | Interpretação adotada |
|---|---|---|
| RNF-1 | A gestão de lançamentos continua operante se a consolidação falhar | A API de lançamentos responde 201 e persiste o lançamento mesmo com a API de consolidação, o Worker, o banco de consolidação **ou o RabbitMQ** fora do ar. Nenhuma chamada síncrona entre os dois sistemas. |
| RNF-2 | A consolidação chega a 50 chamadas por segundo com perda máxima de 5% | Duas leituras, ambas testadas e reportadas: (a) 50 consultas/s de saldo diário na API de consolidação com erro abaixo de 5% e p95 medido; (b) 50 lançamentos/s ingeridos pela gestão e consolidados pelo Worker com **zero** perda, porque a fila é durável e a entrega é at-least-once com idempotência. O desenho supera o requisito e o relatório de carga demonstra. |

Critério de qualidade do guia, adotado como princípio: a menor solução que atende aos requisitos com clareza, integridade financeira, isolamento de falhas, capacidade demonstrável, testes reproduzíveis e documentação suficiente. Questionar antes de abstrair, medir antes de afirmar, documentar antes de justificar.

---

## 2. Ambiguidades de negócio e premissas adotadas

O enunciado não tem interlocutor para tirar dúvidas. Cada ambiguidade recebe uma decisão padrão, registrada aqui e refletida nos critérios de aceite. Trocar uma premissa é uma mudança de SDD, não de código solto.

| # | Ambiguidade | Premissa adotada | Motivo |
|---|---|---|---|
| P1 | O que é "saldo consolidado diário": movimento líquido do dia ou saldo acumulado de fechamento? | **Os dois**, por dia: `totalCredits`, `totalDebits`, `netAmount` (créditos menos débitos) e `closingBalance` (soma dos `netAmount` de todos os dias até a data, inclusive). A consolidação persiste apenas os totais do dia; o acumulado é calculado na consulta. | Persistir só o dia torna a consolidação comutativa: lançamentos retroativos atualizam o dia certo sem recálculo em cascata. O acumulado na consulta é uma soma sobre poucas linhas por lojista. |
| P2 | Saldo do dia pode ser negativo? | Sim. Débitos podem superar créditos. | Fluxo de caixa reflete a realidade; não há regra de limite no enunciado. |
| P3 | Um ou vários lojistas? | **Um lojista.** Sem `merchantId` no modelo. | O enunciado diz "um lojista". Multi-tenant é melhoria futura documentada. |
| P4 | Lançamento pode ser alterado ou excluído? | **Não.** Lançamentos são imutáveis. Correção é um novo lançamento do tipo oposto. Não há endpoints de alteração, exclusão nem estorno formal. | Mantém histórico auditável e consolidação append-only. Estorno com vínculo ao original é melhoria futura. |
| P5 | Valor: tipo, precisão, sinal | `decimal`, `numeric(18,2)` no banco, estritamente positivo, no máximo duas casas decimais, teto 9.999.999.999.999.999,99. O tipo (`Credit` ou `Debit`) é um campo separado; nunca valor com sinal. | Integridade financeira. Rejeitar três casas decimais na borda evita arredondamento silencioso. |
| P6 | Fuso horário e corte do dia financeiro | O cliente informa a **data do lançamento** (`date`, formato `yyyy-MM-dd`) como data pura, sem hora. O servidor registra `createdAt` em UTC. "Hoje", para rejeitar datas futuras, é calculado no fuso `America/Sao_Paulo`, configurável. | Elimina ambiguidade de fuso no dado que importa, a data contábil. O instante de registro é auditoria. |
| P7 | Lançamento com data futura | Rejeitado com 400. Data passada é aceita sem limite. | Fluxo de caixa registra o que aconteceu. Previsões são outro produto. |
| P8 | Consulta de um dia sem lançamentos | Retorna 200 com totais zero e `consolidatedAt` nulo. A consulta por período inclui dias sem lançamentos, com zeros. | Um relatório diário sem buracos é mais útil ao lojista que um 404. |
| P9 | Duplicidade de requisição HTTP (cliente repete o POST) | Fora do escopo; gera dois lançamentos distintos. `Idempotency-Key` é melhoria futura documentada. | Não há regra no enunciado. A idempotência da mensageria é outra camada e está coberta. |
| P10 | Consistência entre registrar e consultar | **Eventual.** A resposta de consulta traz `consolidatedAt` para expor isso. Latência alvo em operação normal: abaixo de 2 s. | Consequência direta do RNF-1. |
| P11 | Autenticação e autorização | Fora do escopo. Documentado no threat model como premissa de rede confiável. | Não pedido; adicionar JWT sem requisito seria complexidade gratuita. |
| P12 | Idioma | Código, identificadores, nomes de projeto, rotas, colunas e filas em inglês, conforme o guia. Comentários, commits, logs, mensagens de erro da API, README e documentação em português. | Identificadores em inglês são a convenção da indústria; tudo o que uma pessoa lê é para o avaliador e o lojista brasileiros. Decidido em 2026-12-12. |

---

## 3. Arquitetura

### 3.1 Visão

Dois sistemas independentes, cada um com Clean Architecture interna, integrados por eventos através de RabbitMQ com Transactional Outbox. Hosts executáveis são três: `Management.Api`, `Consolidation.Api` e `Consolidation.Worker`.

```mermaid
flowchart LR
    C[Lojista / Cliente HTTP]

    subgraph MGMT["Management (gestão de lançamentos)"]
        MA[Management.Api<br/>POST/GET entries<br/>Outbox Relay]
        MDB[(PostgreSQL<br/>cashflow_management)]
        MA --> MDB
    end

    subgraph MQ["RabbitMQ 4.x"]
        EX{{cashflow.events}}
        Q[[consolidation.entry-recorded]]
        DLQ[[.dlq]]
        EX --> Q
        Q -.-> DLQ
    end

    subgraph CONS["Consolidation (saldo diário)"]
        CW[Consolidation.Worker<br/>consome e consolida]
        CA[Consolidation.Api<br/>GET daily-balances]
        CDB[(PostgreSQL<br/>cashflow_consolidation)]
        CW --> CDB
        CA --> CDB
    end

    C -- "registra" --> MA
    C -- "consulta" --> CA
    MA -- "publica EntryRecorded" --> EX
    Q -- "entrega" --> CW
```

### 3.2 Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Monólito modular com um banco | Não demonstra o RNF-1 de forma convincente: uma falha de processo derruba os dois. |
| Dois serviços com chamada HTTP síncrona entre eles | Viola o RNF-1 diretamente; exigiria circuit breaker e fila de retry, que é reinventar mensageria pior. |
| Dois serviços com publicação direta no broker após o commit | Janela de perda entre commit e publish. A Outbox existe para fechar essa janela. |
| Consumidor dentro da Consolidation.Api | Simples e funcional, mas acopla a escala do consumo à da leitura e mistura perfis de carga. O guia pede o Worker separado e a diferença de custo é um projeto host. |
| MassTransit ou Rebus | Ver ADR-0005. |
| EF Core | Ver ADR-0008: Dapper com SQL explícito mostra o UPSERT atômico, o `SKIP LOCKED` e os índices parciais que são o centro da solução. |

### 3.3 Decisões arquiteturais registradas (ADRs)

| ADR | Decisão | Status |
|---|---|---|
| [0001](adr/ADR-0001-clean-architecture-por-contexto.md) | Clean Architecture por contexto; hosts não são camadas | Aceito |
| [0002](adr/ADR-0002-dois-sistemas-independentes.md) | Dois sistemas independentes com bancos separados | Aceito |
| [0003](adr/ADR-0003-integracao-assincrona-por-eventos.md) | Integração assíncrona por eventos (RabbitMQ) | Aceito |
| [0004](adr/ADR-0004-transactional-outbox.md) | Transactional Outbox com relay em processo | Aceito |
| [0005](adr/ADR-0005-rabbitmq-client-direto.md) | RabbitMQ.Client direto, sem framework | Aceito |
| [0006](adr/ADR-0006-worker-como-host-separado.md) | Worker como host separado da Consolidation.Api | Aceito |
| [0007](adr/ADR-0007-um-postgresql-por-contexto-no-compose.md) | Um container PostgreSQL por contexto no Compose | Aceito |
| [0008](adr/ADR-0008-dapper-npgsql-dbup.md) | Dapper + Npgsql + DbUp em vez de EF Core | Aceito |
| [0009](adr/ADR-0009-topologia-codigo-e-policies.md) | Topologia: código declara exchanges, bindings e tipo de fila; policies em `definitions.json` | Aceito |
| [0010](adr/ADR-0010-consolidacao-por-dia-acumulado-na-consulta.md) | Consolidação por dia; acumulado calculado na consulta | Aceito |
| [0011](adr/ADR-0011-ia-com-verificacao.md) | Implementação assistida por IA com direcionamento humano e verificação obrigatória: o que foi delegado, o que foi decidido por pessoa, como o harness torna isso auditável | Aceito |
| [0013](adr/ADR-0013-trace-context-na-outbox.md) | Contexto de rastreamento guardado na Outbox e propagado no cabeçalho AMQP: um trace do POST ao UPSERT | Aceito |
| [0014](adr/ADR-0014-pool-de-canais-no-relay.md) | Relay publica em paralelo por um pool de canais e marca o lote em um comando: o confirm serial limitava a 40 a 60 msg/s | Aceito |
| [0012](adr/ADR-0012-building-blocks-de-hospedagem-e-persistencia.md) | BuildingBlocks de hospedagem e persistência compartilhados pelos hosts e infraestruturas dos dois contextos | Aceito |

### 3.4 Stack

| Área | Escolha | Versão alvo | Nota |
|---|---|---|---|
| Runtime | .NET | 10 (LTS) | SDK 10.0.404 instalado |
| APIs | ASP.NET Core Minimal APIs, `TypedResults`, ProblemDetails, OpenAPI nativo + Swagger UI | 10 | |
| Persistência | Npgsql + Dapper + DbUp (migrações SQL versionadas) | atuais | Sem ORM; SQL em constantes por agregado |
| Mensageria | RabbitMQ.Client | 7.3.0 | Apache-2.0 / MPL-2.0 |
| Broker | `rabbitmq:4.1-management-alpine` | 4.1 | Policies via `definitions.json`; mesma imagem nos testes e no Compose |
| Validação | FluentValidation | 12.x | Forma na borda; regra de negócio no domínio |
| Logs | Serilog, JSON compacto, correlation id | 10.x | |
| Métricas e traces | `System.Diagnostics.Metrics` + OpenTelemetry; exporter OTLP opcional em profile do Compose | atuais | Escopo proporcional |
| Testes | xUnit v3, FluentAssertions 7.2.2, NSubstitute, Testcontainers (PostgreSql, RabbitMq), NetArchTest | atuais | FA 7 permanece Apache-2.0 com correções |
| Carga | k6 via imagem `grafana/k6` | atual | Sem instalação local |
| Containers | Docker, Docker Compose, imagem única parametrizada por projeto | | |
| CI | GitHub Actions: build, testes unitários e de arquitetura; job separado para integração com Docker | | |
| Qualidade | `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild`, `.editorconfig`, nullable | | |

### 3.5 Estrutura do repositório

```
cashflow/
├── src/
│   ├── BuildingBlocks/
│   │   ├── CashFlow.BuildingBlocks.Hosting/              -- correlação, ProblemDetails, health endpoints e sonda, Serilog (ADR-0012)
│   │   ├── CashFlow.BuildingBlocks.Messaging.RabbitMq/   -- conexão, topologia, ChannelGate, backoff, métricas
│   │   └── CashFlow.BuildingBlocks.Persistence.Postgres/ -- migrador DbUp com advisory lock, health check do PostgreSQL
│   ├── Management/
│   │   ├── CashFlow.Management.Domain/
│   │   ├── CashFlow.Management.Application/
│   │   ├── CashFlow.Management.Infrastructure/            -- Dapper, DbUp, Outbox, publisher, relay
│   │   └── CashFlow.Management.Api/
│   └── Consolidation/
│       ├── CashFlow.Consolidation.Domain/
│       ├── CashFlow.Consolidation.Application/
│       ├── CashFlow.Consolidation.Infrastructure/         -- Dapper, DbUp, inbox, consumer, circuit
│       ├── CashFlow.Consolidation.Api/
│       └── CashFlow.Consolidation.Worker/
├── tests/
│   ├── CashFlow.UnitTests/                                 -- domínio, application, infra pura, arquitetura, contrato
│   ├── CashFlow.IntegrationTests/                          -- Testcontainers: persistência, outbox, consumer
│   ├── CashFlow.EndToEndTests/                             -- dois serviços + broker real, cenários de falha
│   └── CashFlow.TestSupport/                               -- ambiente, hosts em processo, IsolationScope, Eventually
├── deploy/
│   └── rabbitmq/ (rabbitmq.conf, definitions.json)
├── docs/
│   ├── SDD.md, architecture.md, threat-model.md, ai-workflow.md, load-test-report.md
│   ├── adr/
│   └── proposals/
├── harness/
│   ├── scripts/   (build, test-unit, test-integration, compose-up, smoke, demo-*, load, dlq-replay, ...)
│   └── evidence/  (saídas registradas das execuções)
├── performance/k6/
├── .github/workflows/ci.yml
├── docker-compose.yml, Dockerfile, .env.example, .editorconfig, Directory.Build.props, Directory.Packages.props, global.json
├── AGENTS.md
└── README.md
```

Contrato do evento **duplicado** em cada contexto (`Management.Application` e `Consolidation.Application`), com teste de contrato que serializa com as opções do produtor e desserializa com as do consumidor. Decisão tomada em 2026-12-12 revertendo o N1 da proposta de mensageria: serviços independentes não compartilham assembly de contrato; o teste é o que impede a divergência.

---

## 4. Responsabilidade de cada projeto

| Projeto | Responsabilidade | Não faz |
|---|---|---|
| `Management.Domain` | `Entry` (lançamento) imutável com invariantes: tipo, valor positivo com 2 casas, teto, data não futura, descrição até 200 caracteres. `EntryType`. Exceções de domínio. | Não conhece banco, HTTP nem mensageria. |
| `Management.Application` | Casos de uso `RecordEntry`, `GetEntryById`, `SearchEntries`. Validadores de forma. Contrato `EntryRecordedV1`. Portas `IEntryRepository`, `ICorrelationContext`, `TimeProvider`. `BusinessCalendarOptions`. | Não publica no broker: só pede ao repositório para gravar lançamento e evento. |
| `Management.Infrastructure` | `EntryRepository` com Dapper: insere lançamento e `outbox_messages` na mesma transação. `OutboxRelay` + `OutboxRelayWorker`. `RabbitMqEventPublisher`. Migrações DbUp. Health checks de PostgreSQL, RabbitMQ e backlog da Outbox. | |
| `Management.Api` | Endpoints, ProblemDetails, correlation id, Serilog, OpenAPI, health `live`/`ready`, `--health-probe` para o HEALTHCHECK do Docker. Hospeda o `OutboxRelayWorker`. | |
| `Consolidation.Domain` | `DailyBalance` (totais do dia), `BalanceEntry` (contribuição de um lançamento, revalida valor e tipo). | |
| `Consolidation.Application` | Caso de uso `ConsolidateEntry` (recebe `EntryRecordedV1`, devolve `Applied` ou `Duplicate`). `GetDailyBalance`, `SearchDailyBalances` com cálculo do acumulado. Porta `IDailyBalanceRepository`. | |
| `Consolidation.Infrastructure` | `DailyBalanceRepository`: inbox + UPSERT na mesma transação; consultas. `RabbitMqConsumerService`, `ConsumerCircuit`, `FailureClassifier`. Migrações DbUp. Health checks. | |
| `Consolidation.Api` | Endpoints de leitura, health. **Não** consome fila. | |
| `Consolidation.Worker` | Host `IHost` genérico que roda `RabbitMqConsumerService`. Health via endpoint mínimo. Escalável por `--scale`. | Não expõe API de negócio. |
| `BuildingBlocks.Messaging.RabbitMq` | `RabbitMqConnection`, `CashFlowTopology`, `ChannelGate`, `EventSerializer`, `AmqpHeaders`, métricas de mensageria. | Não conhece eventos de negócio. |

Testes de arquitetura garantem: Domain não referencia nada além do BCL; Application não referencia Infrastructure, Api, Npgsql, Dapper, RabbitMQ; Management e Consolidation não se referenciam; um tipo por arquivo com o nome do arquivo; namespace espelha a pasta.

---

## 5. Fluxo de dados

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

    C->>MA: POST /api/entries {type, amount, date}
    MA->>MA: valida forma; Entry.Create valida regras
    MA->>MDB: BEGIN; INSERT entries; INSERT outbox_messages; COMMIT
    MA-->>C: 201 Created {id, ...}
    MA->>R: sinal (mesmo processo)
    R->>MDB: claim lote (SKIP LOCKED + lease)
    R->>MQ: publish entry.recorded.v1 (mandatory, confirms)
    MQ-->>R: basic.ack
    R->>MDB: UPDATE published_at
    MQ->>W: deliver (prefetch 16, dispatch 4)
    W->>CDB: BEGIN; INSERT processed_messages; UPSERT daily_balances; COMMIT
    W->>MQ: basic.ack
    C->>CA: GET /api/daily-balances/2026-12-12
    CA->>CDB: SELECT dia + SUM(net) até a data
    CA-->>C: 200 {totals, netAmount, closingBalance, consolidatedAt}
```

Pontos de falha e comportamento, do mais provável ao menos:

| Falha | Comportamento | Evidência |
|---|---|---|
| Worker parado | Fila acumula; API de gestão 201; API de consolidação responde com dados antigos e `consolidatedAt` antigo. Ao voltar, drena. | Demo 1, E2E |
| RabbitMQ parado | Outbox acumula; API de gestão 201 e `/health` Degraded com `pendingMessages`; relay reconecta sozinho. | Demo 2, E2E, T8 |
| PostgreSQL de consolidação parado | Worker pausa consumo e retoma; nada vai para a DLQ. | Demo 3, T7, T17 |
| Management.Api parada | Consolidation.Api continua servindo leituras. | Demo 4 |
| Crash do Worker com mensagens em voo | Broker reentrega; inbox impede dupla contagem. | T10 |
| Relay cai entre publish e marcação | Republica; consumidor conta uma vez. | T11, E2E |
| Mensagem inválida | DLQ imediata com motivo; fila continua. | T5 |
| Bug que derruba o handler em loop | Após 10 entregas, DLQ. | T6 |

---

## 6. Estratégia de Outbox, idempotência, retry e recuperação

Resumo executivo; o detalhe completo, com decisões D1 a D7 e cenários T1 a T21, está na [proposta de mensageria v1.1](proposals/01-mensageria-rabbitmq.md).

- **Outbox:** `outbox_messages` gravada na transação do lançamento. Relay em `BackgroundService` dentro da Management.Api; claim por `UPDATE ... FROM (SELECT ... FOR UPDATE SKIP LOCKED) RETURNING` com lease (`locked_until`) para permitir N réplicas e recuperar linhas de um relay morto; modo drenagem quando o lote vem cheio; sinal em processo após o commit para latência baixa; polling 500 ms como fallback. Publicação com confirms rastreados, `mandatory`, timeout de 10 s, por um pool de 8 canais com até 8 mensagens do lote em voo e marcação das confirmadas em um só `UPDATE` (ADR-0014, achado do teste de carga: um confirm por vez limitava o relay a 40 a 60 msg/s); pausa adaptativa do publisher em nack de fila cheia, conexão bloqueada ou broker fora.
- **Idempotência:** `processed_messages` com unicidade por `message_id` **e** por `entry_id`, `INSERT ... ON CONFLICT DO NOTHING`; zero linhas inseridas significa duplicado e a transação é desfeita sem tocar o saldo. UPSERT atômico em `daily_balances` na mesma transação. Nenhum lock otimista; a PK da inbox e o lock de linha do UPSERT serializam tudo.
- **Retry:** poison vai para a DLQ com `BasicReject` sem requeue. Transiente: retry em processo com backoff (200 ms, 1 s, 3 s). Indisponibilidade de infraestrutura: nack com requeue e pausa do consumidor com probe e backoff até 30 s, meia-abertura. Crash loop: `delivery-limit` 10 via policy, depois DLQ com at-least-once. Ack e nack passam por `ChannelGate` e sempre `multiple: false`.
- **Recuperação:** `AutomaticRecoveryEnabled = false` nos dois lados e um único caminho de reconexão por host, com backoff e jitter. Conexão lazy: o host sobe sem broker. Canal fechado por erro de protocolo é recriado com backoff e logado com `ReplyCode`. Desligamento gracioso: cancel, drenagem de handlers até 10 s, fechamento.
- **Topologia:** código declara `cashflow.events` (topic), `cashflow.dlx` (direct), filas com `x-queue-type=quorum` e bindings. `definitions.json` carregado no boot traz vhost, usuário de desenvolvimento, permissões e a policy da fila de trabalho: `delivery-limit 10`, DLX, routing key da DLQ, `dead-letter-strategy at-least-once`, `overflow reject-publish`, `max-length 1000000`. Smoke test e T21 verificam a policy efetiva.

---

## 7. Contratos de API

### 7.1 Management.Api (porta 5100)

| Método e rota | Entrada | Saída | Erros |
|---|---|---|---|
| `POST /api/entries` | `{ "type": "Credit"\|"Debit", "amount": 1000.00, "date": "2026-12-12", "description": "opcional, 200 chars" }` | `201 Created`, `Location: /api/entries/{id}`, corpo `{ id, type, amount, date, description, createdAt }` | `400` ProblemDetails com campo e motivo: tipo inválido, valor não positivo ou com mais de 2 casas, data futura, JSON malformado |
| `GET /api/entries/{id}` | `id` UUID | `200` corpo acima | `404` ProblemDetails |
| `GET /api/entries?from&to&type&page&pageSize` | filtros opcionais; `pageSize` 1 a 200, padrão 50 | `200 { items[], page, pageSize, totalCount }` ordenado por `date, id` | `400` filtros inválidos |
| `GET /health/live`, `GET /health/ready`, `GET /health` | | `ready` depende só do PostgreSQL. `/health` agrega RabbitMQ (Degraded) e backlog da Outbox (`pendingMessages`, `oldestPendingSeconds`) | |

Cabeçalho `X-Correlation-Id` aceito e devolvido; gerado se ausente; propagado para o evento e para os logs.

### 7.2 Consolidation.Api (porta 5200)

| Método e rota | Entrada | Saída | Erros |
|---|---|---|---|
| `GET /api/daily-balances/{date}` | `date` `yyyy-MM-dd` | `200 { date, totalCredits, totalDebits, netAmount, closingBalance, entriesCount, consolidatedAt }`; dia sem lançamentos retorna zeros e `consolidatedAt: null` | `400` data inválida |
| `GET /api/daily-balances?from&to` | período até 366 dias | `200 { items[] }` um item por dia, dias sem lançamentos incluídos com zeros; `closingBalance` acumulado ao longo do período e dos dias anteriores a `from` | `400` período inválido ou maior que 366 dias |
| `GET /health/live`, `GET /health/ready`, `GET /health` | | `ready` depende só do PostgreSQL de consolidação | |

### 7.3 Consolidation.Worker

Sem API de negócio; escuta na porta 5300 só para saúde. `GET /health/live`; `GET /health/ready` = PostgreSQL + estado do consumidor (`Consuming` saudável; `Connecting`, `Pausing`, `Paused`, `Resuming` e `Stopped` Unhealthy, com motivo e início da pausa, para que o orquestrador tire o Worker do rodízio sem reiniciá-lo); `GET /health` acrescenta `dlq` (Degraded com mensagens aguardando análise; nunca derruba a prontidão) e os contadores do consumidor (`applied`, `duplicates`, `poison`, `requeued`, `retries`, `pauses`, `channelFailures`). O check `topology` previsto na proposta ficou para a etapa 5, junto do smoke que consulta a policy efetiva.

---

## 8. Modelo de dados

### 8.1 cashflow_management

```sql
CREATE TABLE management.entries (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    public_id   uuid NOT NULL,                      -- UUID v7, exposto na API e no evento
    type        varchar(10) NOT NULL CHECK (type IN ('Credit','Debit')),
    amount      numeric(18,2) NOT NULL CHECK (amount > 0),
    entry_date  date NOT NULL,
    description varchar(200) NULL,
    created_at  timestamptz NOT NULL
);
CREATE UNIQUE INDEX ix_entries_public_id ON management.entries (public_id);
CREATE INDEX ix_entries_entry_date_id ON management.entries (entry_date, id);

CREATE TABLE management.outbox_messages (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    message_id      uuid NOT NULL,                  -- = EventId = MessageId AMQP
    message_type    varchar(100) NOT NULL,          -- 'entry.recorded.v1'
    payload         jsonb NOT NULL,
    correlation_id  varchar(64) NULL,
    occurred_at     timestamptz NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    published_at    timestamptz NULL,
    attempts        int NOT NULL DEFAULT 0,
    last_error      varchar(1000) NULL,
    locked_until    timestamptz NULL
);
CREATE UNIQUE INDEX ix_outbox_message_id ON management.outbox_messages (message_id);
CREATE INDEX ix_outbox_pending ON management.outbox_messages (id) WHERE published_at IS NULL;
```

### 8.2 cashflow_consolidation

```sql
CREATE TABLE consolidation.daily_balances (
    entry_date     date PRIMARY KEY,
    total_credits  numeric(20,2) NOT NULL DEFAULT 0 CHECK (total_credits >= 0),
    total_debits   numeric(20,2) NOT NULL DEFAULT 0 CHECK (total_debits >= 0),
    entries_count  int NOT NULL DEFAULT 0 CHECK (entries_count >= 0),
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE consolidation.processed_messages (
    message_id   uuid PRIMARY KEY,
    entry_id     uuid NOT NULL,
    entry_date   date NOT NULL,
    processed_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ix_processed_messages_entry_id ON consolidation.processed_messages (entry_id);
```

Acumulado na consulta: `SELECT COALESCE(SUM(total_credits - total_debits), 0) FROM consolidation.daily_balances WHERE entry_date <= @date`. Para o período, uma única consulta com `SUM(...) OVER (ORDER BY entry_date)` mais o acumulado anterior a `from`.

### 8.3 Evento

```json
{
  "eventId": "01a2...",
  "entryId": "01a2...",
  "type": "Credit",
  "amount": 1000.00,
  "entryDate": "2026-12-12",
  "occurredAt": "2026-12-12T14:03:11.123456+00:00"
}
```

Routing key e `Type` AMQP: `entry.recorded.v1`. Desserialização estrita no consumidor (`RespectRequiredConstructorParameters`, `RespectNullableAnnotations`): campo ausente ou nulo é poison, não um valor padrão silencioso. Mudança incompatível gera `entry.recorded.v2` em outra fila; a v1 continua sendo servida até ser desligada.

---

## 9. Critérios de aceite

| ID | Critério | Verificação |
|---|---|---|
| CA-01 | `POST /api/entries` válido retorna 201 com corpo e `Location`; o lançamento é lido por `GET /api/entries/{id}` com os mesmos valores | Integração |
| CA-02 | Valor zero, negativo, com 3 casas, acima do teto, tipo inválido, data futura e JSON malformado retornam 400 com ProblemDetails indicando o campo | Unitário + integração |
| CA-03 | Crédito 1000 e débito 300 no mesmo dia resultam em `netAmount = 700`, `entriesCount = 2` em até 2 s em operação normal | E2E |
| CA-04 | Dia com mais débitos que créditos tem `netAmount` negativo | E2E |
| CA-05 | Lançamento retroativo atualiza o dia correto e o `closingBalance` de todos os dias posteriores reflete a mudança | E2E |
| CA-06 | Consulta de dia sem lançamentos retorna zeros; período inclui dias vazios; período maior que 366 dias retorna 400 | Integração |
| CA-07 | Com Worker parado, lançamentos continuam sendo aceitos; ao religar, todos são consolidados exatamente uma vez | E2E + demo |
| CA-08 | Com RabbitMQ parado, lançamentos continuam sendo aceitos; `/health/ready` da gestão permanece 200; `/health` reporta Degraded com `pendingMessages`; ao religar, Outbox zera e saldo bate | E2E + demo + T8 |
| CA-09 | Com PostgreSQL de consolidação parado, o Worker pausa, nada vai para a DLQ, e ao religar a fila drena com saldo correto | T7, T17, demo |
| CA-10 | A mesma mensagem entregue duas vezes, inclusive em réplicas distintas simultaneamente, conta uma vez | T2, T3, T10 |
| CA-11 | Mensagem inválida vai para a DLQ com `x-death` e motivo logado, sem alterar saldo e sem bloquear a fila | T5 |
| CA-12 | Mensagem que derruba o handler em loop vai para a DLQ após 10 entregas | T6 |
| CA-13 | Dois Workers processando 1000 mensagens para 10 dias produzem somas exatas e 1000 linhas na inbox | T12 |
| CA-14 | 50 consultas/s de saldo por 2 min: erro < 5%, p95 reportado; 50 lançamentos/s por 2 min: 100% aceitos, 100% consolidados, lag p95 reportado | k6 + relatório |
| CA-15 | `docker compose up --build --wait` sobe tudo sem passos manuais; smoke test passa; policy efetiva da fila confere | Harness |
| CA-16 | Domain e Application não referenciam infraestrutura; serviços não se referenciam | Arquitetura |
| CA-17 | CI verde: build com warnings como erro, unitários e arquitetura; job de integração com Docker | GitHub Actions |
| CA-18 | README permite a outro desenvolvedor executar e entender as decisões sem perguntar nada | Revisão final |

---

## 10. Plano de testes

| Camada | Escopo | Ferramentas | Observação |
|---|---|---|---|
| Unitário | Invariantes de `Entry` e `BalanceEntry`; casos de uso com repositórios substituídos; `FailureClassifier`; `ConsumerCircuit`; `ChannelGate`; backoff; `OutboxRelay` com publisher fake; validadores; contrato produtor→consumidor; arquitetura e convenções de arquivo | xUnit v3, FluentAssertions 7.2.2, NSubstitute, `FakeTimeProvider`, NetArchTest | Roda em todo commit |
| Integração | Repositórios contra PostgreSQL real; relay contra broker real; consumer contra broker e banco reais; cenários T1 a T21 da proposta de mensageria | Testcontainers com as mesmas `rabbitmq.conf` e `definitions.json` do Compose; o broker é parado e religado com `rabbitmqctl stop_app`/`start_app` sem reiniciar o container, então a porta mapeada não muda; `IsolationScope` por teste com banco próprio; os testes que tocam o broker usam a topologia real (para exercitar a policy de verdade) em uma coleção serializada, com purga das filas no início de cada teste, porque parar o broker ou disparar um alarme afeta todas as conexões, não só uma fila | Job de CI separado |
| End-to-end | Os dois serviços hospedados em processo com `WebApplicationFactory`, Worker em processo, broker e bancos em containers; cenários de negócio e de falha | TestSupport | |
| Carga | CA-14 e matriz de D4 (réplicas × dispatch) | k6 via Docker, resultados em `harness/evidence/` e `docs/load-test-report.md` | Não afirmar sem executar |
| Demonstração | Scripts `demo-worker-down`, `demo-broker-down`, `demo-consolidation-db-down`, `demo-management-down`, `dlq-replay` contra o Compose, com saída registrada | harness/scripts | Reproduzível pelo avaliador |


---

## 11. Observabilidade e segurança

- **Logs:** Serilog JSON compacto, `Service`, `CorrelationId`, `MessageId`, `DeliveryCount` em escopo. Sem valores monetários em nível Information; apenas identificadores.
- **Métricas** (`System.Diagnostics.Metrics`, medidores `CashFlow.*`), nomes efetivos: `cashflow.outbox.pending`, `cashflow.outbox.oldest_pending_age`, `cashflow.outbox.publisher_paused`, `cashflow.messaging.published`, `cashflow.messaging.publish_failures{reason}`, `cashflow.messaging.consumed{outcome}`, `cashflow.messaging.dead_lettered{reason}`, `cashflow.messaging.consumer_pauses{reason}`, `cashflow.consolidation.consumer_state{state}`, `cashflow.management.entries_recorded{type}`, mais latências de confirm e de handler e as instrumentações padrão (ASP.NET Core, HttpClient, runtime, Npgsql). Expostas via OpenTelemetry; exportação OTLP quando `OTEL_EXPORTER_OTLP_ENDPOINT` existe. Em vez de um *profile* do Compose, uma sobreposição (`docker-compose.observability.yml`) sobe o Aspire Dashboard e aponta os hosts para ele: um profile não consegue mudar as variáveis dos hosts já definidos.
- **Traces:** `traceparent` guardado na Outbox e propagado no header AMQP (ADR-0013); span de publicação filho do span HTTP de origem, span de consumo filho do de publicação. Spans do Npgsql sem pai (relay, health checks, amostrador do backlog) são descartados antes do exportador (`RootDatabaseSpanFilter`): sem isso, em minutos, eram dezenas de vezes mais numerosos que os traces de negócio. Logs do Serilog carregam `@tr`/`@sp`; os escritos por `ILogger` também seguem por OTLP, e o log de requisição do Serilog fica só no console, porque no OTLP a requisição já é o span HTTP.
- **Health:** `live` sempre 200 se o processo responde; `ready` depende só do banco do próprio serviço; `/health` agrega dependências com `Degraded`. Todo check tem prazo de 2 s: estourado, reporta Unhealthy em vez de atrasar a sonda (achado da etapa 5).
- **Segurança:** segredos via variáveis de ambiente e `.env` fora do git; `.env.example` versionado; usuário de desenvolvimento do RabbitMQ em `definitions.json` com hash e documentado como dev-only; imagem runtime sem SDK, usuário não root; validação de entrada em duas camadas; ProblemDetails sem stack trace; sem autenticação por premissa P11. Threat model enxuto em `docs/threat-model.md`.

---

## 12. Riscos, trade-offs e fora de escopo

| Risco ou trade-off | Mitigação ou decisão |
|---|---|
| Policy do RabbitMQ não aplicada deixa a fila sem DLX | Smoke test e T21 verificam policy efetiva; health `topology` opcional; Compose é a única forma documentada de subir |
| `definitions.json` em nó limpo não cria usuário padrão | O arquivo traz vhost, usuário e permissões |
| Contenção na linha do dia corrente sob carga | Medido na etapa 7 (`docs/load-test-report.md`): com todos os lançamentos no mesmo dia, o consumo satura entre 100 e 160 msg/s nesta máquina em qualquer combinação de réplicas e dispatch, porque o lock da linha serializa os handlers; três vezes a taxa exigida, e a agregação em lote em memória antes do `UPSERT` fica como evolução documentada |
| Crescimento de `processed_messages` e `outbox_messages` | Sem limpeza no escopo (D7); retenção de 30 dias com particionamento mensal documentada |
| Ordem de eventos não garantida com concorrência | Irrelevante: consolidação é soma comutativa; documentado |
| Mudança de semântica do `x-delivery-count` no RabbitMQ 4.3+ | Retry de aplicação não depende dele; delivery-limit só para crash loop |
| Duas cópias do contrato podem divergir | Teste de contrato produtor→consumidor em todo commit |
| Mais código de infraestrutura por não usar framework | ADR-0005; cenários T1 a T21; etapas pequenas com testes reais |

**Fora de escopo, documentado no README como melhorias futuras:** multi-lojista; autenticação e autorização; `Idempotency-Key` no POST; estorno formal com vínculo; limpeza e particionamento das tabelas de inbox e outbox; `LISTEN/NOTIFY` no relay; fila de retry com TTL para dependências externas; Kubernetes, gateway, cache distribuído; CDC.

---

## 13. Plano de execução em etapas

Cada etapa segue o mesmo protocolo: apresentar plano e arquivos; aguardar aprovação; implementar; rodar build e os testes pertinentes; reportar resultados reais; commit com mensagem que cita a etapa e o resultado dos testes. Os scripts do harness são criados na etapa 0 e evoluem junto.

| Etapa | Entrega | Gate de saída |
|---|---|---|
| 0. Fundação | Solução, `Directory.Build.props` com analisadores e warnings como erro, `Directory.Packages.props`, `.editorconfig`, `global.json`, projetos vazios com referências corretas, testes de arquitetura, `AGENTS.md`, `harness/scripts/build` e `test-unit`, CI mínimo, README esqueleto, ADRs 0001 a 0004 | Build verde; arquitetura verde; CI verde |
| 1. Domínio e aplicação da gestão | `Entry`, `EntryType`, exceções; casos de uso; validadores; contrato `EntryRecordedV1`; testes unitários | Unitários verdes; cobertura das invariantes P5 e P7 |
| 2. Persistência e API da gestão | DbUp, `EntryRepository` com Outbox na mesma transação, endpoints, ProblemDetails, correlation id, health, OpenAPI; testes de integração com Testcontainers | CA-01, CA-02 verdes |
| 3. Mensageria: BuildingBlocks e relay | `RabbitMqConnection`, `CashFlowTopology`, `ChannelGate`, publisher com confirms e timeout, `OutboxRelay` com lease, drenagem e pausa adaptativa; `definitions.json`; testes T8, T11, T15, T19 | Testes verdes; policy efetiva verificada em teste |
| 4. Consolidação | Domínio, inbox + UPSERT, `ConsolidateEntry`, consumer com `FailureClassifier` e `ConsumerCircuit`, `Consolidation.Worker`, `Consolidation.Api` com acumulado; testes T1 a T7, T10, T12, T16, T17, T20, T21; ADRs 0006, 0008, 0009, 0010 | CA-03 a CA-06, CA-09 a CA-13 verdes |
| 5. Compose e demonstrações | Dockerfile único, Compose com dois PostgreSQL, RabbitMQ com definições, três hosts, `--wait`, health probes; scripts de smoke e de demo; ADR-0007 | CA-07, CA-08, CA-15 executados com evidência em `harness/evidence/` |
| 6. Observabilidade e segurança | Métricas, OTel, profile `observability`, threat model | Métricas visíveis no dashboard; threat model revisado |
| 7. Carga | Scripts k6, execução dos dois cenários e da matriz D4, relatório | CA-14 com números reais |
| 8. Documentação e publicação | README completo com roteiro de avaliação em 10 minutos, `architecture.md` com diagramas Mermaid, `ai-workflow.md`, ADR-0011, limitações e melhorias, revisão de segredos, repositório público | CA-17, CA-18; checklist de publicação |

Ordem de valor para o avaliador, se o tempo apertar: 0, 1, 2, 4, 3, 5, 8, 7, 6. O tempo não é restrição declarada, então a ordem numérica é a adotada.

**Andamento:**

| Etapa | Situação | Evidência |
|---|---|---|
| 0 | Concluída em 2026-12-13 | Build 0 avisos; 10 testes; CI verde |
| 1 | Concluída em 2026-12-13 | Build 0 avisos; 77 testes unitários (invariantes P4 a P7, validadores, casos de uso, calendário P6, serialização do evento) |
| 2 | Concluída em 2026-12-13 | Build 0 avisos; 92 unitários; 22 de integração com PostgreSQL real (CA-01, CA-02, migração concorrente, atomicidade lançamento + Outbox, health, correlation id) |
| 3 | Concluída em 2026-12-13 | Build 0 avisos; 132 unitários; 41 de integração com PostgreSQL e RabbitMQ reais: policy efetiva (T21 antecipado), publisher com confirms e `mandatory`, claim com lease e `SKIP LOCKED` concorrente, T8, T11, T15, T19, reconexão após `close_all_connections` e `stop_app` |
| 4a | Concluída em 2026-12-13 | Dividida em 4a (domínio, aplicação, persistência e API da consolidação; BuildingBlocks de hospedagem e persistência, ADR-0012) e 4b (consumidor, Worker, cenários de broker, ponta a ponta). Build 0 avisos; 176 unitários; 60 de integração: inbox + UPSERT concorrente (CA-10, CA-13 reduzido), CA-04, CA-05 e CA-06 na API, contrato produtor → consumidor, migração dos dois contextos |
| 4b | Concluída em 2026-12-13 | Build 0 avisos; 247 unitários; 71 de integração; 5 ponta a ponta. Consumidor com `FailureClassifier`, `ConsumerCircuit` e desligamento gracioso; Worker com `/health/ready` pelo estado do consumidor; T1 a T7, T10, T12, T16, T17, T20 contra broker e banco reais (PostgreSQL parado e religado em container próprio); CA-03, CA-04, CA-05, CA-07 e CA-08 com os três hosts em processo; ADR-0006 e ADR-0009 |
| 5 | Concluída em 2026-12-13 | `Dockerfile` multi-stage único (alpine, usuário não root, `HEALTHCHECK` pela própria aplicação); Compose com dois PostgreSQL, RabbitMQ com definições e os três hosts, `--wait` retornando com os seis saudáveis; `compose-up`, `smoke` e quatro demonstrações de falha (Worker, broker, banco da consolidação e gestão parados e religados) com evidência em `harness/evidence/` (CA-15 pelo `compose-up` e `smoke`; CA-07 e CA-08 também contra containers reais); job de Compose no CI; ADR-0007 |
| 6 | Concluída em 2026-12-13 | Build 0 avisos; 267 unitários; 73 de integração; 5 ponta a ponta; auditoria de dependências sem vulnerabilidade. Prazo de 2 s por health check; OpenTelemetry nos três hosts (métricas, traces e logs por OTLP opcional; spans de SQL sem pai descartados); `traceparent` na Outbox e no cabeçalho AMQP com spans de publicação e consumo (ADR-0013); gauges da Outbox e do consumidor; sobreposição do Compose com Aspire Dashboard; `docs/threat-model.md`; auditoria de dependências no CI; testes unitários e de integração novos (`TracePropagationTests` com hosts, broker e bancos reais) |
| 7 | Concluída em 2026-12-13 | Build 0 avisos; 269 unitários; 73 de integração; 5 ponta a ponta. Cenários k6 de leitura e escrita com sonda de lag, `docker-compose.load.yml`, `harness/scripts/load` (read, write com Worker parado no meio, matriz D4), `docs/load-test-report.md` com números reais; achado: relay saturava em 50/s por confirm serial, corrigido com pool de canais e marcação em lote (ADR-0014) |
| 8 | Concluída em 2026-12-13 | Build 0 avisos; 269 unitários; 73 de integração; 5 ponta a ponta. README final com roteiro de avaliação em 10 minutos e limitações a partir do §12 (CA-18); ADR-0011; `harness/scripts/dlq-replay` (shovel dinâmico, demonstração com evento válido e inválido) e `secrets-scan` (todo o histórico do git: sem PDF, `.env`, token ou credencial fora do lugar), ambos no CI; `.ps1` gravando evidência em UTF-8 com as mesmas linhas dos `.sh`; modelo de ameaças revisado; repositório público em 2026-12-13 com CI verde (CA-17), checklist abaixo |

**Checklist de publicação (etapa 8, 2026-12-13):**

| Item | Como foi verificado | Resultado |
|---|---|---|
| Enunciado em PDF nunca versionado | `secrets-scan`, verificação 1, sobre todo o histórico (`git log --all --name-only`) | ok |
| `.env`, chaves e certificados fora do histórico; `.env` no `.gitignore` | `secrets-scan`, verificação 1 | ok |
| Nenhum token, chave privada ou URI com senha literal em linha adicionada em qualquer commit | `secrets-scan`, verificação 2 | ok |
| Credenciais de desenvolvimento do broker e dos bancos só nos arquivos que as declaram como tal; `appsettings` versionados sem senha | `secrets-scan`, verificação 3 | ok |
| Modelo de ameaças revisado antes da publicação | `docs/threat-model.md`, cabeçalho e linha "Segredos no repositório" | ok |
| README executável por outro desenvolvedor (CA-18) | Roteiro de avaliação em 10 minutos executado nesta máquina; cada passo com evidência em `harness/evidence/` | ok |
| CI verde no último commit antes da publicação (CA-17) | Run 49188342464 em `cc00a5e`: build e unitários, integração, Compose com smoke, demonstrações e replay da DLQ | ok |
| Repositório público | `gh repo edit --visibility public`; `gh repo view` confirma `PUBLIC` | ok |
| CI verde no estado público | Run 49189372694 em `7c6d89b`, já com o repositório público: os três jobs verdes | ok |

---

## 14. Resposta à seção 12 do guia

| Item pedido | Onde está |
|---|---|
| Resumo do problema e requisitos explícitos | §1 |
| Ambiguidades de negócio que precisam de decisão | §2, com decisão padrão em cada uma |
| Arquitetura proposta e justificativa | §3 |
| Responsabilidade de cada projeto, API versus Worker | §4 |
| Fluxo de dados do lançamento à consolidação | §5 |
| Estratégia de Outbox, idempotência, retry e recuperação | §6 e proposta de mensageria v1.1 |
| Plano de testes, incluindo carga e falha/recuperação | §10 e §9 |
| Riscos, trade-offs e fora de escopo | §12 |
| Plano de execução em etapas | §13 |
