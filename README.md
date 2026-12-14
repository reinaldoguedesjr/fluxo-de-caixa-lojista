# Fluxo de Caixa do Lojista

Solução em C# / .NET 10 para o desafio técnico de Desenvolvedor de Software: um lojista registra créditos e débitos e consulta o saldo consolidado por dia. Dois sistemas independentes, integrados por eventos, de modo que o registro de lançamentos continua funcionando mesmo com a consolidação, o banco dela ou o próprio broker fora do ar.

> **Estado: entrega completa, etapas 0 a 8 de 8.** Os dois sistemas estão completos e integrados. A API de gestão registra lançamentos e publica os eventos pela Outbox, sobrevivendo a broker parado, fila cheia e conexão bloqueada. O Worker de consolidação consome cada evento exatamente uma vez (inbox + UPSERT na mesma transação), pausa sozinho quando o banco cai e retoma quando ele volta, manda mensagens inválidas para a DLQ e expõe sua prontidão. A API de consolidação responde o saldo por dia e por período. Os critérios de aceite ponta a ponta (CA-03, CA-04, CA-05, CA-07 e CA-08) passam com os três hosts, broker e bancos reais. Tudo sobe com um comando, `docker compose up --build --wait`, e seis scripts do harness provam contra esse ambiente que a gestão segue aceitando lançamentos com Worker, broker ou banco da consolidação parados, e que tudo se consolida quando eles voltam (seção "Subir o ambiente completo"). Os três hosts emitem métricas, traces e logs por OpenTelemetry, um lançamento é rastreável do `POST` ao saldo em um único trace, e o Compose tem uma sobreposição que sobe o Aspire Dashboard para ver tudo isso (seção "Observabilidade"). A carga foi medida com k6: 50 consultas/s e 50 lançamentos/s por 2 minutos, sem erro e sem perda, com o lag lançamento → saldo medido de ponta a ponta; a primeira medição encontrou o relay saturando e o desenho mudou (seção "Carga"). A DLQ tem reprocessamento por shovel dinâmico, demonstrado por script, e o histórico do git passou por revisão de segredos antes de o repositório ficar público. Este README só descreve o que existe e foi verificado; a evidência de cada afirmação está em `harness/evidence/`, e o plano que gerou tudo isso, com a situação de cada etapa, em [docs/SDD.md](docs/SDD.md), seção 13.

## Visão em um minuto

- **Management** registra lançamentos imutáveis e grava, na mesma transação, um evento em uma Transactional Outbox.
- Um relay publica o evento no **RabbitMQ** com confirmação do broker.
- **Consolidation.Worker** consome o evento de forma idempotente e atualiza o saldo do dia com um UPSERT atômico.
- **Consolidation.Api** responde o saldo consolidado por dia e por período.

Decisões e justificativas: [docs/architecture.md](docs/architecture.md), [docs/adr/](docs/adr/) e [docs/SDD.md](docs/SDD.md).

## Roteiro de avaliação em 10 minutos

Com Docker e o .NET SDK 10 instalados (seção "Pré-requisitos"), na raiz do repositório, em Bash:

| Passo | Comando | O que esperar | Tempo |
|---|---|---|---|
| 1. Compilar e testar sem Docker | `./harness/scripts/build.sh && ./harness/scripts/test-unit.sh` | 0 avisos; 269 testes unitários, de arquitetura e de contrato verdes | ~2 min |
| 2. Subir tudo | `./harness/scripts/compose-up.sh` | seis serviços saudáveis; APIs em `localhost:5100` e `localhost:5200` | ~2 min na primeira vez (constrói as imagens) |
| 3. Smoke | `./harness/scripts/smoke.sh` | três sondas em `200`, policy da fila com DLX, crédito e débito no saldo do dia, DLQ vazia, `SMOKE OK` | 10 s |
| 4. Uma falha e a recuperação | `./harness/scripts/demo-broker-down.sh` | broker parado: 20 lançamentos aceitos com `/health` em `Degraded` e os eventos na Outbox; religado: a Outbox esvazia e os 20 chegam ao saldo | ~1 min |
| 5. Reprocessar a DLQ | `./harness/scripts/dlq-replay.sh --demo` | um evento válido semeado na DLQ chega ao saldo após o replay; o inválido volta à DLQ; `DLQ REPLAY OK` | 30 s |
| 6. Ver um lançamento do `POST` ao saldo em um trace | `./harness/scripts/compose-up.sh --observability`, um `POST /api/entries` (seção "Endpoints da gestão") e `http://localhost:18888` | um trace com três serviços: a requisição, a publicação pela Outbox, o consumo com o `UPSERT` | 1 min |
| 7. Carga curta | `LOAD_DURATION=20s ./harness/scripts/load.sh write` | 50 lançamentos/s aceitos, 100% consolidados, lag lançamento → saldo impresso | ~2 min |

Em PowerShell, os mesmos scripts com `.ps1` (`-Observability`, `-Demo` e `$env:LOAD_DURATION = '20s'`). Cada passo grava `harness/evidence/<nome>.log`; os logs versionados são as execuções desta máquina. Para desfazer tudo: `./harness/scripts/compose-down.sh`. Depois, as decisões: [docs/architecture.md](docs/architecture.md) (diagramas), [docs/SDD.md](docs/SDD.md) (premissas, critérios de aceite e plano), [docs/adr/](docs/adr/) e [docs/ai-workflow.md](docs/ai-workflow.md) (como a IA foi usada e o que a verificação mudou).

## Pré-requisitos

| Ferramenta | Versão | Para quê |
|---|---|---|
| .NET SDK | 10.0.404 ou superior na linha 10.0 (ver `global.json`) | Compilar e testar |
| Docker e Docker Compose | Docker 24+ | Testes de integração (PostgreSQL e RabbitMQ via Testcontainers) e ambiente local |
| Bash ou PowerShell | | Scripts em `harness/scripts` |

## Como executar

Para ver tudo funcionando com um comando, vá direto a "Subir o ambiente completo". As seções anteriores a ela servem para compilar, testar e rodar cada host à mão.

### Compilar e rodar os testes que não dependem de Docker

```bash
./harness/scripts/build.sh
./harness/scripts/test-unit.sh
```

Em PowerShell: `.\harness\scripts\build.ps1` e `.\harness\scripts\test-unit.ps1`.

Ou diretamente:

```bash
dotnet build CashFlow.slnx -c Release
dotnet test tests/CashFlow.UnitTests -c Release
```

Cada script grava a saída em `harness/evidence/` com data e commit, e é o mesmo comando que o CI executa.

### Rodar os testes de integração (PostgreSQL e RabbitMQ reais via Testcontainers)

```bash
./harness/scripts/test-integration.sh
```

Em PowerShell: `.\harness\scripts\test-integration.ps1`. Precisa de Docker em execução. O script roda duas suítes. A de integração sobe um `postgres:17-alpine` (dois bancos por teste, um por contexto, como em produção) e um `rabbitmq:4.1-management-alpine` carregado com os mesmos `deploy/rabbitmq/rabbitmq.conf` e `definitions.json` do ambiente: os testes exercitam a policy real da fila, param e religam o broker com `rabbitmqctl` e param e religam um PostgreSQL próprio para provar a recuperação. A ponta a ponta (`tests/CashFlow.EndToEndTests`) hospeda Management.Api, Consolidation.Worker e Consolidation.Api em processo contra o mesmo broker e bancos reais e prova CA-03, CA-04, CA-05, CA-07 (Worker parado e religado) e CA-08 (broker parado e religado).

### Rodar a API de gestão localmente

O caminho mais curto é o Compose, na seção "Subir o ambiente completo"; esta e as próximas seções mostram cada host subindo à mão, com PostgreSQL e RabbitMQ em containers avulsos. O broker lê as definições de `deploy/rabbitmq` (vhost, usuário `cashflow` de desenvolvimento, permissões e a policy da fila de trabalho):

```bash
docker run -d --name cashflow-pg -e POSTGRES_USER=cashflow -e POSTGRES_PASSWORD=troque-me -e POSTGRES_DB=cashflow_management -p 5432:5432 postgres:17-alpine
docker run -d --name cashflow-mq -p 5672:5672 -p 15672:15672 \
  -v "$PWD/deploy/rabbitmq/rabbitmq.conf:/etc/rabbitmq/rabbitmq.conf:ro" \
  -v "$PWD/deploy/rabbitmq/definitions.json:/etc/rabbitmq/definitions.json:ro" \
  rabbitmq:4.1-management-alpine
export ConnectionStrings__Management="Host=localhost;Port=5432;Database=cashflow_management;Username=cashflow;Password=troque-me"
export RabbitMq__Password="cashflow-dev"
dotnet run --project src/Management/CashFlow.Management.Api
```

A API aplica as migrações ao iniciar e escuta em `http://localhost:5100`. Swagger UI em `http://localhost:5100/swagger`; documento OpenAPI em `/openapi/v1.json`. A interface do RabbitMQ fica em `http://localhost:15672` (usuário `cashflow`, senha `cashflow-dev`, **credencial de desenvolvimento**: o hash está em `definitions.json` e é gerado por `harness/scripts/rabbitmq-hash-password`). Sem broker, a API sobe e funciona do mesmo jeito; os eventos esperam na Outbox e `/health` mostra `rabbitmq: Degraded`.

### Endpoints da gestão

| Método e rota | O que faz | Respostas |
|---|---|---|
| `POST /api/entries` | Registra um crédito ou débito | `201` com `Location`; `400` ProblemDetails com `errors` por campo |
| `GET /api/entries/{id}` | Consulta um lançamento | `200`; `404` ProblemDetails |
| `GET /api/entries?from&to&type&page&pageSize` | Lista com filtros opcionais, ordenada por data e inserção | `200 { items, page, pageSize, totalCount }`; `400` filtros inválidos |
| `GET /health/live` | O processo responde | `200` |
| `GET /health/ready` | Pronta para atender: depende só do PostgreSQL | `200` ou `503` |
| `GET /health` | Agregado com detalhe: PostgreSQL, backlog da Outbox (`pendingMessages`, `oldestPendingSeconds`) e RabbitMQ (`relayPaused`, `relayTotalPublished`); broker fora é `Degraded`, nunca `Unhealthy` | `200` com JSON |

```bash
curl -s -X POST http://localhost:5100/api/entries \
  -H "Content-Type: application/json" -H "X-Correlation-Id: demo-1" \
  -d '{"type":"Credit","amount":1500.00,"date":"2026-12-12","description":"venda balcão"}'

curl -s "http://localhost:5100/api/entries?type=credit&pageSize=10"

curl -s -X POST http://localhost:5100/api/entries \
  -H "Content-Type: application/json" \
  -d '{"type":"Credit","amount":10.001,"date":"2026-12-12"}'
# 400 {"title":"Requisição inválida","status":400,"errors":{"amount":["O valor deve ter no máximo duas casas decimais."]}}
```

O cabeçalho `X-Correlation-Id` é aceito e devolvido em toda resposta; se ausente ou malformado, a API gera um. Ele segue no evento como `correlation_id` AMQP.

### Como o evento chega ao broker

O relay da Outbox roda como serviço hospedado dentro da Management.Api (detalhe em [docs/proposals/01-mensageria-rabbitmq.md](docs/proposals/01-mensageria-rabbitmq.md), §3 e §8):

- Após o commit de um lançamento, um sinal em processo acorda o relay; polling de 500 ms é o fallback. Ele reivindica até 100 linhas pendentes com `UPDATE ... FROM (SELECT ... FOR UPDATE SKIP LOCKED)` e lease de 30 s em `locked_until`, então N réplicas dividem o trabalho e uma réplica morta libera suas linhas sozinha.
- Cada mensagem é publicada em `cashflow.events` com routing key `entry.recorded.v1`, publisher confirms e `mandatory`; `published_at` só é preenchido depois do `basic.ack` do broker. Propriedades AMQP: `message_id` = id do evento, `type`, `content_type`, `correlation_id`, `timestamp`, entrega persistente.
- Falha do broker (parado, fila cheia com `reject-publish`, conexão bloqueada por alarme ou confirm que não chega em 10 s) interrompe o lote, devolve as linhas não tentadas e pausa o relay com backoff de 1 s a 30 s com jitter. Mensagem sem fila (`basic.return`) é reagendada sozinha; as demais seguem. Não há máximo de tentativas: o evento tem que sair, e o atraso aparece em `/health`.
- A topologia (exchanges `cashflow.events` e `cashflow.dlx`, filas quorum `consolidation.entry-recorded` e `.dlq`, bindings) é declarada pelo código de forma idempotente; `delivery-limit 10`, DLX, `at-least-once`, `reject-publish` e `max-length` vêm da policy em `deploy/rabbitmq/definitions.json`, e um teste verifica a policy efetiva no broker.
- A recuperação automática do cliente RabbitMQ fica desligada: há um único caminho de reconexão, manual, com backoff e jitter, e a conexão abre sob demanda, então a API sobe com o broker fora.

Cenários cobertos por testes de integração contra broker e banco reais: broker parado durante 50 lançamentos (todos `201`, tudo publicado ao religar), queda entre o confirm e a marcação (republica com o mesmo `message_id`), fila cheia (nack, pausa, retomada) e conexão bloqueada por alarme de memória (sem tentativas inúteis até o desbloqueio).

### Rodar a API de consolidação localmente

Banco próprio, separado do da gestão (ADR-0002). A API só lê; quem escreve o saldo é o Worker, abaixo:

```bash
docker run -d --name cashflow-pg-consolidation -e POSTGRES_USER=cashflow -e POSTGRES_PASSWORD=troque-me -e POSTGRES_DB=cashflow_consolidation -p 5433:5432 postgres:17-alpine
export ConnectionStrings__Consolidation="Host=localhost;Port=5433;Database=cashflow_consolidation;Username=cashflow;Password=troque-me"
dotnet run --project src/Consolidation/CashFlow.Consolidation.Api
```

A API aplica as migrações ao iniciar e escuta em `http://localhost:5200`; Swagger UI em `/swagger`.

### Endpoints da consolidação

| Método e rota | O que faz | Respostas |
|---|---|---|
| `GET /api/daily-balances/{date}` | Saldo de um dia: `totalCredits`, `totalDebits`, `netAmount`, `entriesCount`, `consolidatedAt` e `closingBalance` acumulado até o dia | `200`; dia sem lançamentos devolve zeros e `consolidatedAt: null`; `400` data mal formada |
| `GET /api/daily-balances?from&to` | Um item por dia do período fechado, dias vazios incluídos, `closingBalance` correndo desde antes de `from` | `200 { items }`; `400` datas ausentes, invertidas ou período acima de 366 dias |
| `GET /health/live`, `/health/ready`, `/health` | Como na gestão; `ready` depende só do PostgreSQL de consolidação | `200` ou `503` |

```bash
curl -s http://localhost:5200/api/daily-balances/2026-12-12
# {"date":"2026-12-12","totalCredits":0,"totalDebits":0,"netAmount":0,"closingBalance":0,"entriesCount":0,"consolidatedAt":null}

curl -s "http://localhost:5200/api/daily-balances?from=2026-12-01&to=2026-12-31"
```

### Rodar o Worker de consolidação localmente

Mesmo banco da API de consolidação e mesmo broker da gestão ([ADR-0006](docs/adr/ADR-0006-worker-como-host-separado.md)). O Worker aplica as migrações ao iniciar, declara a topologia (idempotente, a mesma que a gestão declara) e passa a consumir a fila `consolidation.entry-recorded`:

```bash
export ConnectionStrings__Consolidation="Host=localhost;Port=5433;Database=cashflow_consolidation;Username=cashflow;Password=troque-me"
export RabbitMq__Password="cashflow-dev"
dotnet run --project src/Consolidation/CashFlow.Consolidation.Worker
```

Não tem endpoints de negócio; escuta em `http://localhost:5300` só para saúde:

| Rota | O que responde |
|---|---|
| `GET /health/live` | `200` enquanto o processo está vivo |
| `GET /health/ready` | `200` só enquanto consome; `503` sem conexão com o broker, em pausa por banco fora ou encerrando. Serve para o orquestrador tirar o Worker do rodízio sem reiniciá-lo: a retomada é automática |
| `GET /health` | Todos os checks: `postgres`; `consumer` com estado, motivo e início da pausa e os contadores `applied`, `duplicates`, `poison`, `requeued`, `retries`, `pauses`, `channelFailures`; `dlq`, `Degraded` se houver mensagens aguardando análise |

O que o consumidor garante, verificado por testes contra broker e banco reais em `tests/CashFlow.IntegrationTests/Consolidation`:

- Cada evento é aplicado uma vez: entrega repetida pelo broker e republicação pela Outbox são reconhecidas pela inbox e confirmadas sem alterar o saldo.
- Mensagem inválida (tipo desconhecido, `message_id` ausente ou diferente do `eventId`, JSON fora do contrato, valor não positivo) vai para a DLQ `consolidation.entry-recorded.dlq` com `x-first-death-reason = rejected`, e a fila continua fluindo.
- Falha transitória do banco (timeout, deadlock, serialização) é repetida em processo em 200 ms, 1 s e 3 s, sem devolver a mensagem.
- Banco fora do ar: a mensagem volta à fila sem ack, o consumo pausa (um único disparo mesmo com quatro handlers falhando ao mesmo tempo), `/health/ready` passa a `503`, a fila acumula e a DLQ fica vazia. Um probe `SELECT 1` fora do pool, com backoff de 1 s a 30 s, decide a retomada; tudo é aplicado quando o banco volta. Provado parando e religando um PostgreSQL real.
- Conexão com o broker derrubada no meio do processamento: nada se perde nem se duplica; os acks perdidos viram reentregas que a inbox absorve.
- Rede de segurança: uma mensagem devolvida dez vezes vai para a DLQ pelo `delivery-limit` da policy ([ADR-0009](docs/adr/ADR-0009-topologia-codigo-e-policies.md)).
- Desligamento gracioso: cancela o consumo, espera os handlers em voo por até 10 s e só então fecha; o que não foi confirmado volta à fila.
- Cinco mil mensagens com dez por cento inválidas terminam com 4500 aplicadas, 500 na DLQ e zero falhas de canal.

### Subir o ambiente completo

Com Docker, um comando sobe tudo: dois PostgreSQL (um por contexto, [ADR-0007](docs/adr/ADR-0007-um-postgresql-por-contexto-no-compose.md)), RabbitMQ com as definições de `deploy/rabbitmq`, a API de gestão, o Worker e a API de consolidação, cada um em sua imagem, construídas por um único `Dockerfile` multi-stage parametrizado pelo projeto:

```bash
docker compose up --build --wait
```

O `--wait` só retorna quando os seis serviços estão saudáveis: os bancos por `pg_isready`, o broker por `rabbitmq-diagnostics` e os hosts pela própria aplicação (`--health-probe`, sem `curl` na imagem). Os hosts aplicam suas migrações ao iniciar e sobem na ordem das dependências (`depends_on` com `condition: service_healthy`); a API de gestão depende só do seu banco, de propósito: ela precisa subir e funcionar sem broker.

| Serviço | Endereço no host |
|---|---|
| API de gestão | `http://localhost:5100` (`/health`, `/api/entries`) |
| API de consolidação | `http://localhost:5200` (`/health`, `/api/daily-balances/{data}`) |
| Worker de consolidação | `http://localhost:5300` (só `/health*`) |
| RabbitMQ | AMQP em `localhost:5672`; interface em `http://localhost:15672` (usuário `cashflow`, senha `cashflow-dev`) |

Os bancos não publicam portas. As credenciais vêm de variáveis com padrões de desenvolvimento; para trocá-las, copie `.env.example` para `.env` (ignorado pelo git). A senha do RabbitMQ precisa bater com o hash em `deploy/rabbitmq/definitions.json` (gerado por `harness/scripts/rabbitmq-hash-password`). As imagens rodam em Release, com usuário não root e sem Swagger (ele só existe em Development).

Scripts do harness sobre esse ambiente, em Bash e PowerShell, cada um gravando `harness/evidence/<nome>.log`:

| Script | O que prova |
|---|---|
| `compose-up` | Constrói as imagens e sobe os seis serviços com `--wait`; com `--observability`, sobe também o Aspire Dashboard e aponta os hosts para ele |
| `smoke` | Três sondas em `200`, policy efetiva na fila (com DLQ e `delivery-limit`), um crédito e um débito consolidados no saldo do dia, DLQ vazia |
| `demo-worker-down` | Worker parado: a gestão aceita 20 lançamentos e a fila acumula 20; ao religar, tudo chega ao saldo e a DLQ segue vazia |
| `demo-broker-down` | Broker parado: a gestão aceita 20 lançamentos com `/health` em `Degraded` e os eventos na Outbox; ao religar, a Outbox esvazia e os 20 chegam ao saldo |
| `demo-consolidation-db-down` | Banco da consolidação parado: a gestão aceita 20 lançamentos, o Worker pausa (`/health/ready` em `503`, estado `Paused`) e a fila segura as mensagens; ao religar o banco, o Worker retoma sozinho e consolida tudo |
| `demo-management-down` | Gestão parada: as consultas de saldo e o Worker seguem prontos; ao religar, a gestão volta a aceitar lançamentos sem intervenção |
| `load` | Carga com k6 (CA-14): `read`, `write` e `matrix` da decisão D4; confere que 100% do aceito chegou ao saldo e mede o lag lançamento → saldo (seção "Carga") |
| `dlq-replay` | Reprocessa a DLQ com um shovel dinâmico do broker, que move as mensagens de volta a `cashflow.events` com confirmação e se apaga ao terminar; com `--demo`, semeia um evento válido e um inválido na DLQ e prova que o válido chega ao saldo e só o inválido volta |
| `audit-packages` | `dotnet list package --vulnerable --include-transitive` em toda a solução; falha se houver vulnerabilidade conhecida (também roda no CI) |

Cada demonstração religa o que a anterior tenha deixado parado antes de começar. Para derrubar tudo e apagar os volumes: `./harness/scripts/compose-down.sh` (ou `docker compose down -v`).

### Observabilidade

Os três hosts são instrumentados com OpenTelemetry sempre: métricas (ASP.NET Core, HttpClient, runtime, Npgsql e os medidores `CashFlow.*`), traces (requisições HTTP, exceto `/health*`, comandos SQL e os spans de publicação e consumo) e logs (Serilog, também encaminhados ao provedor do OpenTelemetry). A exportação só liga quando `OTEL_EXPORTER_OTLP_ENDPOINT` está definida; sem ela, nada sai do processo e nenhum coletor é exigido. Para ver tudo isso localmente, uma sobreposição do Compose sobe o [Aspire Dashboard](https://learn.microsoft.com/dotnet/aspire/fundamentals/dashboard/standalone) e aponta os hosts para ele:

```bash
docker compose -f docker-compose.yml -f docker-compose.observability.yml up --build --wait
# ou: ./harness/scripts/compose-up.sh --observability
```

O dashboard fica em `http://localhost:18888` (sem autenticação, só para desenvolvimento). Nele:

- **Traces.** Um `POST /api/entries` com o cabeçalho `traceparent` (ou sem ele; a API cria o trace) aparece como um único trace com três serviços: a requisição na gestão, o span `cashflow.events publish` do relay da Outbox e o span `consolidation.entry-recorded process` do Worker, com os `INSERT`/`UPSERT` do Npgsql dentro. O relay roda fora de qualquer requisição, por isso o `traceparent` é guardado na própria linha da Outbox e viaja no cabeçalho AMQP ([ADR-0013](docs/adr/ADR-0013-trace-context-na-outbox.md)).
- **Métricas.** `cashflow.outbox.pending` e `cashflow.outbox.oldest_pending_age` (o atraso da Outbox), `cashflow.outbox.publisher_paused`, `cashflow.messaging.published`, `cashflow.messaging.publish_failures{reason}`, `cashflow.messaging.consumed{outcome}`, `cashflow.messaging.dead_lettered{reason}`, `cashflow.consolidation.consumer_state{state}`, `cashflow.management.entries_recorded{type}`, além das métricas padrão de HTTP, runtime e Npgsql. Os nomes efetivos estão no [SDD](docs/SDD.md), seção 11.
- **Logs.** Os eventos estruturados da aplicação, com `TraceId`/`SpanId`, filtráveis por trace. O log de requisição do Serilog fica só no console: no dashboard, a requisição já é o span HTTP. Os comandos SQL do relay, dos health checks e do amostrador da Outbox, que rodam sem requisição nem mensagem, não viram traces soltos: o span sem pai é descartado antes do exportador.

Capturas do dashboard com esse ambiente: [traces](docs/images/aspire-traces.png), [um trace do `POST` ao saldo](docs/images/aspire-trace-detail.png), [métricas](docs/images/aspire-metrics.png) e [logs](docs/images/aspire-logs.png).

Cada health check tem prazo de 2 s; estourado, o check responde `Unhealthy` em vez de segurar a sonda. O inventário de ativos, fronteiras de confiança e ameaças (STRIDE) está em [docs/threat-model.md](docs/threat-model.md). Antes de o repositório ficar público, `harness/scripts/secrets-scan` varreu todo o histórico do git: nenhum `.pdf`, `.env`, chave ou certificado em commit algum, nenhum padrão de token conhecido, credenciais de desenvolvimento só nos arquivos que as declaram como tal (`harness/evidence/secrets-scan.log`); o mesmo script roda no CI.

### Carga

O CA-14 pede 50 chamadas por segundo com perda abaixo de 5%. O harness mede as duas leituras possíveis com k6, rodando pela imagem `grafana/k6` dentro da rede do Compose, sem instalar nada:

```bash
./harness/scripts/load.sh read            # 50 consultas/s de saldo por 2 min: erro < 5%, p95 reportado
./harness/scripts/load.sh write           # 50 lançamentos/s por 2 min: 100% aceitos e 100% consolidados, lag medido
./harness/scripts/load.sh write -o 60     # o mesmo, com o Worker parado por 60 s no meio: a fila acumula e drena sozinha
./harness/scripts/load.sh matrix          # réplicas do Worker {1, 2} × dispatch {1, 4, 8}
```

O cenário de escrita leva junto uma sonda que mede o lag lançamento → saldo de ponta a ponta, e o script só termina depois de conferir que tudo o que a gestão aceitou chegou ao saldo. Resultados desta máquina, com a leitura do que eles significam e do que não significam, em [docs/load-test-report.md](docs/load-test-report.md). O resumo:

| Cenário | Resultado |
|---|---|
| Leitura, 50/s por 2 min | 6001 consultas, 0 erros, p95 de 3,7 ms |
| Escrita, 50/s por 2 min | 6001 aceitos, 0 recusados, 100% consolidados; lag p50 de 116 ms e p95 de 617 ms |
| Worker parado 60 s durante a escrita | fila sobe a cerca de 3 mil, drena sozinha ao religar, 100% consolidados sem intervenção |
| Matriz D4 | indistinguível a 50/s: o consumidor não é o gargalo nessa taxa |

O teste de carga mudou o sistema uma vez: na primeira medição o relay da Outbox, que publicava uma mensagem por vez à espera de cada confirm, saturava exatamente em 50/s e o lag passava de 10 s. O relay passou a publicar por um pool de canais, com marcação em lote ([ADR-0014](docs/adr/ADR-0014-pool-de-canais-no-relay.md)). Com o Worker parado, a drenagem mostrou o limite seguinte, no consumidor: todos os lançamentos do mesmo dia disputam a mesma linha de saldo, e o paralelismo não ajuda; a solução (agregar em memória antes do `UPSERT`) está documentada e fora desta entrega.

## Estrutura do repositório

```
src/
  BuildingBlocks/
    CashFlow.BuildingBlocks.Hosting                correlação, ProblemDetails, health com prazo, sonda do Docker, Serilog, OpenTelemetry (hosts)
    CashFlow.BuildingBlocks.Messaging.RabbitMq     conexão, topologia, ChannelGate, backoff, métricas, traceparent no cabeçalho AMQP
    CashFlow.BuildingBlocks.Persistence.Postgres   migrador DbUp com advisory lock, health check do PostgreSQL
  Management/     Domain, Application, Infrastructure, Api    gestão de lançamentos
  Consolidation/  Domain, Application, Infrastructure, Api, Worker   consolidação diária
tests/
  CashFlow.UnitTests          unitários, arquitetura, contrato
  CashFlow.IntegrationTests   Testcontainers: PostgreSQL e RabbitMQ reais, injeção de falhas no Worker
  CashFlow.EndToEndTests      os três hosts em processo contra broker e bancos reais: CA-03, CA-04, CA-05, CA-07, CA-08
  CashFlow.TestSupport        ambiente comum das suítes com containers
deploy/docker/entrypoint.sh   entrada das imagens: exec dotnet, para o SIGTERM chegar ao processo
deploy/rabbitmq/              rabbitmq.conf e definitions.json (vhost, usuário dev, policy) usados por Compose e testes
docs/                         SDD, arquitetura, ADRs, propostas técnicas, modelo de ameaças, relatório de carga, fluxo de trabalho com IA
harness/                      scripts de verificação, smoke, demonstrações de falha, replay da DLQ, revisão de segredos e evidências das execuções
Dockerfile                    imagem multi-stage única para os três hosts, parametrizada pelo projeto
docker-compose.yml            dois PostgreSQL, RabbitMQ e os três hosts, com health checks para o --wait
docker-compose.observability.yml  sobreposição: Aspire Dashboard e exportação OTLP dos hosts
docker-compose.load.yml       sobreposição: k6 na rede do Compose, Worker escalável e dispatch por variável
performance/k6/               cenários k6 de leitura e escrita com sonda de lag
.env.example                  variáveis do Compose com os padrões de desenvolvimento
.github/workflows/ci.yml      revisão de segredos no histórico, build com avisos como erro, testes unitários, auditoria de dependências, integração com Docker, Compose com smoke, demonstrações e replay da DLQ; carga sob demanda
```

## Regras de negócio já implementadas

Decididas no SDD (§2) porque o enunciado não as fixa, e verificadas por testes em `tests/CashFlow.UnitTests/Management`:

- Lançamento tem tipo `Credit` ou `Debit` e valor sempre positivo; o sinal nunca vai no valor.
- Valor com no máximo duas casas decimais e teto de `numeric(18,2)`; `10.000` é aceito e normalizado para `10.00`, `10.001` é rejeitado.
- Data contábil informada pelo cliente sem hora; data futura é rejeitada, e "hoje" é calculado no fuso `America/Sao_Paulo`, configurável.
- Descrição opcional, até 200 caracteres, aparada nas pontas.
- Lançamentos são imutáveis: não há alteração nem exclusão; correção é um novo lançamento do tipo oposto.
- Erros de validação apontam o campo em camelCase, com mensagem em português, e todos são devolvidos de uma vez.
- Ao registrar, o lançamento e o evento `entry.recorded.v1` são gravados na mesma transação (Transactional Outbox); se um falha, nenhum fica.
- O evento só é marcado como publicado depois que o broker confirma; se o processo cair entre o confirm e a marcação, o evento sai de novo com o mesmo `message_id`, e cabe ao consumidor ignorar a repetição.

Consolidação, verificadas por testes em `tests/CashFlow.UnitTests/Consolidation` e contra PostgreSQL real:

- O saldo de um dia é a soma dos créditos, a soma dos débitos e a contagem de lançamentos daquele dia; `netAmount` é créditos menos débitos e pode ser negativo. A soma é comutativa: a ordem de chegada dos eventos não importa e um lançamento retroativo atualiza só o dia dele ([ADR-0010](docs/adr/ADR-0010-consolidacao-por-dia-acumulado-na-consulta.md)).
- `closingBalance` é o acumulado de todos os dias até o consultado, calculado na leitura; mudar um dia passado muda o fechamento de todos os seguintes.
- Cada evento conta uma vez: a inbox `processed_messages` tem chave em `message_id` e índice único em `entry_id`, gravada na mesma transação do UPSERT do saldo. Entrega repetida pelo broker ou republicação pela Outbox não soma de novo.
- Evento com tipo fora de `Credit`/`Debit`, valor não positivo, com mais de duas casas ou identificador vazio é mensagem inválida: nada é gravado e o Worker a envia para a DLQ com o motivo.
- Consulta de dia sem lançamentos devolve zeros e `consolidatedAt` nulo; período tem no máximo 366 dias e inclui os dias vazios.

## Convenções

- Identificadores de código em inglês; comentários, commits, logs, mensagens de erro e documentação em português.
- Avisos de compilador, analisadores e estilo são erros de build.
- Um tipo por arquivo, arquivo com o nome do tipo, namespace espelhando a pasta. Verificado por teste.
- Dependências apontam para dentro: hosts → Infrastructure → Application → Domain. Verificado por teste.

## Como este projeto foi construído

Com direcionamento humano e implementação assistida por IA, em etapas pequenas, cada uma com plano aprovado antes do código e build e testes reais depois. A decisão de trabalhar assim, com o que ela exige e o que ela não cobre, está no [ADR-0011](docs/adr/ADR-0011-ia-com-verificacao.md). O processo, o que foi decidido por pessoa, onde a pessoa corrigiu o agente e o que a verificação contra infraestrutura real mudou no caminho estão em [docs/ai-workflow.md](docs/ai-workflow.md). As instruções que o agente segue estão em [AGENTS.md](AGENTS.md).

## Limitações e melhorias futuras

O que ficou fora de propósito, com o ponto onde entraria. Cada item é uma decisão registrada no [SDD](docs/SDD.md) (§2 e §12) ou no [modelo de ameaças](docs/threat-model.md), não um esquecimento:

- **Um único lojista (P3).** Não há `merchant_id` em lançamentos, saldos nem no evento. Multi-lojista é uma coluna nas duas tabelas, no contrato e nas rotas, e uma chave composta no `UPSERT`; o desenho não muda.
- **Sem autenticação nem autorização (P11).** O sistema assume rede confiável na frente das APIs; é a maior lacuna e está declarada como tal no modelo de ameaças. Entraria como JWT nos hosts ou no gateway, sem tocar o domínio.
- **Sem `Idempotency-Key` no `POST` (P9).** Um cliente que repete o `POST /api/entries` depois de um timeout cria dois lançamentos. A chave entraria como cabeçalho opcional e coluna única em `entries`. A idempotência da mensageria, que é outra camada, está coberta.
- **Estorno sem vínculo (P4).** Correção é um lançamento do tipo oposto; não há referência ao lançamento corrigido nem estado "estornado".
- **Agregação em lote no consumidor.** Todos os lançamentos do mesmo dia disputam a mesma linha de saldo, e o consumo satura entre 100 e 160 mensagens/s nesta máquina, três vezes o requisito ([relatório de carga](docs/load-test-report.md)). Agregar as mensagens de um lote em memória, por dia, antes do `UPSERT` remove a contenção sem mudar o modelo.
- **Retenção da inbox e da Outbox (D7).** `processed_messages` e `outbox_messages` crescem sem limpeza; a evolução prevista é retenção de 30 dias com particionamento mensal.
- **`LISTEN/NOTIFY` no relay.** O relay acorda por sinal em processo e polling de 500 ms; com várias réplicas da API, um `NOTIFY` do PostgreSQL acordaria todas sem polling.
- **Fila de retry com TTL.** Falhas transitórias são repetidas em processo (200 ms, 1 s, 3 s) e falhas de infraestrutura pausam o consumo; uma dependência externa lenta pediria uma fila de retry com TTL em vez de segurar o handler.
- **Operação além do Compose.** Kubernetes, gateway, cache distribuído, TLS dentro da rede, rotação de segredos, um usuário do broker por host e CDC ficaram fora; o Compose é o único ambiente entregue, e a interface do RabbitMQ e o Aspire Dashboard ficam sem autenticação, publicados só em `localhost`.
