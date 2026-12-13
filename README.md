# Fluxo de Caixa do Lojista

Solução em C# / .NET 10 para o desafio técnico de Desenvolvedor de Software: um lojista registra créditos e débitos e consulta o saldo consolidado por dia. Dois sistemas independentes, integrados por eventos, de modo que o registro de lançamentos continua funcionando mesmo com a consolidação, o banco dela ou o próprio broker fora do ar.

> **Estado atual: etapas 0 a 2 de 8 concluídas.** A API de gestão de lançamentos está funcional contra PostgreSQL: registra e consulta lançamentos, grava o evento na Outbox na mesma transação, responde erros em ProblemDetails, devolve correlation id, expõe health checks e OpenAPI. **Ainda não há publicação no RabbitMQ, consolidação de saldo nem Docker Compose**: os eventos ficam pendentes na Outbox até a etapa 3. Este README é atualizado a cada etapa e só descreve o que já existe e foi verificado. O plano completo está em [docs/SDD.md](docs/SDD.md), seção 13.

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
| Docker e Docker Compose | Docker 24+ | Testes de integração e ambiente local (a partir da etapa 2) |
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

### Rodar os testes de integração (PostgreSQL real via Testcontainers)

```bash
./harness/scripts/test-integration.sh
```

Em PowerShell: `.\harness\scripts\test-integration.ps1`. Precisa de Docker em execução; a suíte sobe um container `postgres:17-alpine` e cria um banco por teste.

### Rodar a API de gestão localmente

Até a etapa 5 não há Compose, então o PostgreSQL sobe à mão:

```bash
docker run -d --name cashflow-pg -e POSTGRES_USER=cashflow -e POSTGRES_PASSWORD=troque-me -e POSTGRES_DB=cashflow_management -p 5432:5432 postgres:17-alpine
export ConnectionStrings__Management="Host=localhost;Port=5432;Database=cashflow_management;Username=cashflow;Password=troque-me"
dotnet run --project src/Management/CashFlow.Management.Api
```

A API aplica as migrações ao iniciar e escuta em `http://localhost:5100`. Swagger UI em `http://localhost:5100/swagger`; documento OpenAPI em `/openapi/v1.json`.

### Endpoints da gestão

| Método e rota | O que faz | Respostas |
|---|---|---|
| `POST /api/entries` | Registra um crédito ou débito | `201` com `Location`; `400` ProblemDetails com `errors` por campo |
| `GET /api/entries/{id}` | Consulta um lançamento | `200`; `404` ProblemDetails |
| `GET /api/entries?from&to&type&page&pageSize` | Lista com filtros opcionais, ordenada por data e inserção | `200 { items, page, pageSize, totalCount }`; `400` filtros inválidos |
| `GET /health/live` | O processo responde | `200` |
| `GET /health/ready` | Pronta para atender: depende só do PostgreSQL | `200` ou `503` |
| `GET /health` | Agregado com detalhe, incluindo backlog da Outbox (`pendingMessages`, `oldestPendingSeconds`) | `200` com JSON |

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

O cabeçalho `X-Correlation-Id` é aceito e devolvido em toda resposta; se ausente ou malformado, a API gera um.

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
docs/                         SDD, arquitetura, ADRs, propostas técnicas, fluxo de trabalho com IA
harness/                      scripts de verificação e evidências das execuções
.github/workflows/ci.yml      build com avisos como erro e testes unitários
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

## Convenções

- Identificadores de código em inglês; comentários, commits, logs, mensagens de erro e documentação em português.
- Avisos de compilador, analisadores e estilo são erros de build.
- Um tipo por arquivo, arquivo com o nome do tipo, namespace espelhando a pasta. Verificado por teste.
- Dependências apontam para dentro: hosts → Infrastructure → Application → Domain. Verificado por teste.

## Como este projeto foi construído

Com direcionamento humano e implementação assistida por IA, em etapas pequenas, cada uma com plano aprovado antes do código e build e testes reais depois. O processo, o que foi decidido por pessoa e o que foi delegado estão em [docs/ai-workflow.md](docs/ai-workflow.md). As instruções que o agente segue estão em [AGENTS.md](AGENTS.md).

## Limitações e melhorias futuras

Lista mantida na seção 12 do [SDD](docs/SDD.md) e consolidada aqui na etapa final.
