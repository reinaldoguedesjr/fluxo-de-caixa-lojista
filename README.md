# Fluxo de Caixa do Lojista

Solução em C# / .NET 10 para o desafio técnico de Desenvolvedor de Software: um lojista registra créditos e débitos e consulta o saldo consolidado por dia. Dois sistemas independentes, integrados por eventos, de modo que o registro de lançamentos continua funcionando mesmo com a consolidação, o banco dela ou o próprio broker fora do ar.

> **Estado atual: etapas 0 a 3 de 8 concluídas.** A API de gestão de lançamentos está funcional contra PostgreSQL e RabbitMQ: registra e consulta lançamentos, grava o evento na Outbox na mesma transação e um relay hospedado na própria API publica cada evento no broker com confirmação, sobrevivendo a broker parado, fila cheia e conexão bloqueada. **Ainda não há consolidação de saldo nem Docker Compose**: as mensagens ficam na fila `consolidation.entry-recorded` até a etapa 4. Este README é atualizado a cada etapa e só descreve o que já existe e foi verificado. O plano completo está em [docs/SDD.md](docs/SDD.md), seção 13.

## Visão em um minuto

- **Management** registra lançamentos imutáveis e grava, na mesma transação, um evento em uma Transactional Outbox.
- Um relay publica o evento no **RabbitMQ** com confirmação do broker.
- **Consolidation.Worker** consome o evento de forma idempotente e atualiza o saldo do dia com um UPSERT atômico.
- **Consolidation.Api** responde o saldo consolidado por dia e por período.

Decisões e justificativas: [docs/architecture.md](docs/architecture.md), [docs/adr/](docs/adr/) e [docs/SDD.md](docs/SDD.md).

## Pré-requisitos

| Ferramenta | Versão | Para quê |
|---|---|---|
| .NET SDK | 10.0.404 ou superior na linha 10.0 (ver `global.json`) | Compilar e testar |
| Docker e Docker Compose | Docker 24+ | Testes de integração (PostgreSQL e RabbitMQ via Testcontainers) e ambiente local |
| Bash ou PowerShell | | Scripts em `harness/scripts` |

## Como executar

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

Em PowerShell: `.\harness\scripts\test-integration.ps1`. Precisa de Docker em execução. A suíte sobe um `postgres:17-alpine` (um banco por teste) e um `rabbitmq:4.1-management-alpine` carregado com os mesmos `deploy/rabbitmq/rabbitmq.conf` e `definitions.json` do ambiente: os testes exercitam a policy real da fila, e param e religam o broker com `rabbitmqctl` para provar a recuperação.

### Rodar a API de gestão localmente

Até a etapa 5 não há Compose, então PostgreSQL e RabbitMQ sobem à mão. O broker lê as definições de `deploy/rabbitmq` (vhost, usuário `cashflow` de desenvolvimento, permissões e a policy da fila de trabalho):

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

### Subir o ambiente completo

Entra na etapa 5 com `docker compose up --build --wait`. Ainda não disponível.

## Estrutura do repositório

```
src/
  BuildingBlocks/CashFlow.BuildingBlocks.Messaging.RabbitMq   infraestrutura de mensageria compartilhada
  Management/     Domain, Application, Infrastructure, Api    gestão de lançamentos
  Consolidation/  Domain, Application, Infrastructure, Api, Worker   consolidação diária
tests/
  CashFlow.UnitTests          unitários, arquitetura, contrato
  CashFlow.IntegrationTests   Testcontainers: PostgreSQL e RabbitMQ reais
  CashFlow.EndToEndTests      os dois sistemas juntos, cenários de falha
  CashFlow.TestSupport        ambiente comum das suítes com containers
deploy/rabbitmq/              rabbitmq.conf e definitions.json (vhost, usuário dev, policy) usados por Compose e testes
docs/                         SDD, arquitetura, ADRs, propostas técnicas, fluxo de trabalho com IA
harness/                      scripts de verificação e evidências das execuções
.github/workflows/ci.yml      build com avisos como erro, testes unitários e job de integração com Docker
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
- O evento só é marcado como publicado depois que o broker confirma; se o processo cair entre o confirm e a marcação, o evento sai de novo com o mesmo `message_id`, e cabe ao consumidor (etapa 4) ignorar a repetição.

## Convenções

- Identificadores de código em inglês; comentários, commits, logs, mensagens de erro e documentação em português.
- Avisos de compilador, analisadores e estilo são erros de build.
- Um tipo por arquivo, arquivo com o nome do tipo, namespace espelhando a pasta. Verificado por teste.
- Dependências apontam para dentro: hosts → Infrastructure → Application → Domain. Verificado por teste.

## Como este projeto foi construído

Com direcionamento humano e implementação assistida por IA, em etapas pequenas, cada uma com plano aprovado antes do código e build e testes reais depois. O processo, o que foi decidido por pessoa e o que foi delegado estão em [docs/ai-workflow.md](docs/ai-workflow.md). As instruções que o agente segue estão em [AGENTS.md](AGENTS.md).

## Limitações e melhorias futuras

Lista mantida na seção 12 do [SDD](docs/SDD.md) e consolidada aqui na etapa final.
