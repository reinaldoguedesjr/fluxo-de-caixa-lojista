# ADR-0012: BuildingBlocks de hospedagem e persistência compartilhados

**Status:** Aceito. **Data:** 2026-12-13.

## Contexto

Até a etapa 3, só a mensageria era compartilhada (`CashFlow.BuildingBlocks.Messaging.RabbitMq`), porque a topologia precisa ser idêntica nos dois lados. Ao começar a consolidação, ficou claro que a `Management.Api` e a `Management.Infrastructure` tinham mais código que o segundo contexto repetiria sem alterar uma linha: middleware de correlação, handler de exceções em ProblemDetails, endpoints e escrita dos health checks, sonda `--health-probe` para o Docker, configuração do Serilog, migrador DbUp com advisory lock e health check do PostgreSQL.

Os dois sistemas devem continuar independentes (ADR-0002): não podem referenciar o domínio, a aplicação nem a infraestrutura um do outro.

## Decisão

Dois projetos novos em `src/BuildingBlocks`, ao lado da mensageria:

- **`CashFlow.BuildingBlocks.Hosting`**: `CorrelationContext` e `CorrelationIdMiddleware`, `ApiExceptionHandler` (corpo ilegível → 400 com o campo; resto → 500 sem detalhes), `ProblemResults` e `ProblemTitles`, `HealthEndpoints` (`live`, `ready`, `/health`, com a tag de prontidão decidida por cada host), `HealthProbe`, `HealthResponseWriter`, `CashFlowSerilog`. Referenciado só pelos hosts.
- **`CashFlow.BuildingBlocks.Persistence.Postgres`**: `DatabaseMigrator` parametrizado por `MigrationTarget` (esquema, assembly dos scripts, chave do lock, nome para logs) e `PostgresHealthCheck`. Referenciado pelas `Infrastructure`.

O que é de cada contexto fica no contexto: scripts SQL, repositórios, portas, handler de exceções de domínio (a gestão traduz `EntryValidationException` para 400 em um `IExceptionHandler` próprio registrado antes do comum), adaptador do `ICorrelationContext` para a aplicação.

Os tipos de resultado da camada de aplicação (`Result<T>`, `ValidationError`) **não** foram extraídos: são cinco arquivos pequenos sem dependência, e a camada de aplicação de um contexto não deve depender de um projeto de infraestrutura compartilhada. Ficaram duplicados, e o teste de arquitetura garante que nenhuma `Application` referencia os BuildingBlocks.

Regras verificadas pelos testes de arquitetura: nenhum BuildingBlock conhece `CashFlow.Management` nem `CashFlow.Consolidation`; `Domain` e `Application` não referenciam nenhum BuildingBlock; `Infrastructure` não referencia `Hosting`.

## Alternativas

- **Duplicar os arquivos em `Consolidation.Api` e `Consolidation.Infrastructure`:** mais fiel a "cada serviço com o seu", ao custo de dois lugares para corrigir o mesmo bug de hospedagem. Rejeitada pela pessoa em 2026-12-13.
- **Um único `BuildingBlocks.Common`:** misturaria ASP.NET Core com Npgsql e DbUp, e a `Infrastructure` passaria a carregar o framework web sem usá-lo. Dois projetos com dependências distintas evitam isso.
- **Pacote NuGet interno:** correto para vários repositórios; aqui tudo vive na mesma solução e a referência de projeto basta.

## Consequências

- Um host novo (o Worker, na etapa 4b) nasce com correlação, health e logs iguais aos demais em poucas linhas.
- Um teste de hospedagem (por exemplo, da validação do correlation id) roda uma vez para todos os hosts.
- Mudanças de hospedagem passam a afetar os dois sistemas ao mesmo tempo; é o que se quer para formato de erro, health e log, e é por isso que regra de negócio nunca entra aqui.
