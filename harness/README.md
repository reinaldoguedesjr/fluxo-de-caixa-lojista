# Harness de verificação

Scripts que executam, de forma repetível, as verificações que sustentam cada afirmação feita na documentação. Todo script grava sua saída em `harness/evidence/<nome>.log`, com data em UTC, commit e código de saída, sobrescrevendo a execução anterior. O histórico das evidências fica no git.

O CI (`.github/workflows/ci.yml`) roda os mesmos comandos. O que passa localmente é o que passa lá.

| Script | O que faz | Precisa de Docker |
|---|---|---|
| `build.sh` / `build.ps1` | `dotnet build` em Release com avisos como erro | Não |
| `test-unit.sh` / `test-unit.ps1` | Testes unitários, de arquitetura e de contrato | Não |
| `test-integration.sh` / `test-integration.ps1` | Duas suítes, em sequência: integração (`test-integration.log`) e ponta a ponta (`test-e2e.log`), ambas com Testcontainers (PostgreSQL e RabbitMQ reais) | Sim |
| `rabbitmq-hash-password.sh` / `rabbitmq-hash-password.ps1` | Gera o `password_hash` (SHA-256 com salt) de um usuário para `deploy/rabbitmq/definitions.json`; não grava evidência | Não |

Scripts previstos nas próximas etapas: `compose-up`, `smoke`, `demo-worker-down`, `demo-broker-down`, `demo-consolidation-db-down`, `demo-management-down`, `dlq-replay`, `load`.
