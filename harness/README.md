# Harness de verificação

Scripts que executam, de forma repetível, as verificações que sustentam cada afirmação feita na documentação. Todo script grava sua saída em `harness/evidence/<nome>.log`, com data em UTC, commit e código de saída, sobrescrevendo a execução anterior. O histórico das evidências fica no git.

O CI (`.github/workflows/ci.yml`) roda os mesmos comandos. O que passa localmente é o que passa lá.

| Script | O que faz | Precisa de Docker |
|---|---|---|
| `build.sh` / `build.ps1` | `dotnet build` em Release com avisos como erro | Não |
| `test-unit.sh` / `test-unit.ps1` | Testes unitários, de arquitetura e de contrato | Não |
| `test-integration.sh` / `test-integration.ps1` | Duas suítes, em sequência: integração (`test-integration.log`) e ponta a ponta (`test-e2e.log`), ambas com Testcontainers (PostgreSQL e RabbitMQ reais) | Sim |
| `rabbitmq-hash-password.sh` / `rabbitmq-hash-password.ps1` | Gera o `password_hash` (SHA-256 com salt) de um usuário para `deploy/rabbitmq/definitions.json`; não grava evidência | Não |
| `compose-up.sh` / `compose-up.ps1` | `docker compose up --build --wait`: constrói as três imagens e só retorna com os seis serviços saudáveis; com `--observability` (`-Observability`) inclui `docker-compose.observability.yml`, que sobe o Aspire Dashboard em `localhost:18888` e aponta os hosts para ele | Sim |
| `compose-down.sh` / `compose-down.ps1` | `docker compose down -v`: derruba tudo e apaga os volumes; não grava evidência | Sim |
| `smoke.sh` / `smoke.ps1` | Sobre o ambiente do Compose: três sondas em `200`, policy efetiva na fila, um crédito e um débito consolidados, DLQ vazia | Sim |
| `demo-worker-down.sh` / `.ps1` | Para o Worker, registra 20 lançamentos, mostra a fila acumulando, religa e espera os 20 no saldo | Sim |
| `demo-broker-down.sh` / `.ps1` | Para o RabbitMQ, registra 20 lançamentos com a gestão em `Degraded`, religa e espera a Outbox esvaziar e os 20 no saldo | Sim |
| `demo-consolidation-db-down.sh` / `.ps1` | Para o PostgreSQL da consolidação, registra 20 lançamentos, mostra o Worker em `Paused` com `/health/ready` em `503`, religa e espera a retomada automática | Sim |
| `demo-management-down.sh` / `.ps1` | Para a API de gestão, mostra consulta de saldo e Worker prontos, religa e registra um lançamento | Sim |
| `load.sh` / `load.ps1` | Carga com k6 pela imagem `grafana/k6` na rede do Compose (`docker-compose.load.yml`): `read` (50 consultas/s de saldo por 2 min), `write [-r N] [-d N] [-o S]` (50 lançamentos/s por 2 min com N réplicas do Worker e dispatch N; `-o S` para o Worker por S s no meio) e `matrix` (réplicas {1, 2} × dispatch {1, 4, 8} e tabela comparativa). Confere que 100% do aceito chegou ao saldo e grava em `evidence/load/` o resumo JSON do k6 e um chave=valor por execução | Sim |
| `audit-packages.sh` / `audit-packages.ps1` | `dotnet list package --vulnerable --include-transitive` na solução inteira; falha se o relatório JSON contiver vulnerabilidades. Roda no job de build do CI | Não |
| `dlq-replay.sh` / `dlq-replay.ps1` | Reprocessa a DLQ (proposta §4.4): liga o plugin `rabbitmq_shovel` no container e cria um shovel dinâmico que move as mensagens de `consolidation.entry-recorded.dlq` para `cashflow.events` com confirmação e se apaga ao terminar. Com `--demo` (`-Demo`), antes semeia a DLQ com um evento válido (publicado direto no DLX, como se tivesse morrido antes de uma correção) e um inválido, e confere que o válido chega ao saldo e só o inválido volta à DLQ. Roda no job de Compose do CI | Sim |
| `secrets-scan.sh` / `secrets-scan.ps1` | Revisão de segredos em **todo o histórico** do git: nenhum `.pdf`, `.env`, chave ou certificado em commit algum; nenhum padrão de token conhecido em linha adicionada; credenciais de desenvolvimento só nos arquivos que as declaram como tal; `appsettings` versionados sem senha. Falha com qualquer achado. Roda no job de build do CI com histórico completo | Não |

As demonstrações exigem o ambiente de pé (`compose-up`) e começam religando qualquer serviço que a anterior tenha deixado parado, então podem rodar em qualquer ordem. Com o dashboard de observabilidade de pé, `smoke` e `demo-*` detectam o container `cashflow-aspire-dashboard-1` e incluem a sobreposição em toda chamada ao Compose, para que um religamento não recrie os hosts sem as variáveis do OTLP. As funções comuns (sondas, POST de lançamentos, leitura do saldo e da fila, espera com prazo) ficam em `demo-lib.sh` e `demo-lib.ps1`.

A carga (`load`) escala o Worker com `--scale` e, por isso, usa `docker-compose.load.yml`, que tira a porta publicada do Worker e injeta `Consumer__DispatchConcurrency`; ao terminar, o script devolve o ambiente ao padrão (um Worker com a porta 5300). `LOAD_RATE` e `LOAD_DURATION` ajustam o alvo para ensaios curtos.

As funções comuns dos `.ps1` que gravam evidência ficam em `lib.ps1`: o `Tee-Object` do PowerShell 5.1 grava UTF-16LE, e `Tee-Evidence` grava UTF-8 sem BOM com quebra LF, igual ao `tee` dos `.sh`, para que o mesmo arquivo de evidência saia idêntico dos dois shells e o `grep` do CI o leia.
