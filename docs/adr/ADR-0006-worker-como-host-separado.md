# ADR-0006: Worker de consolidação como host separado da Consolidation.Api

**Status:** Aceito. **Data:** 2026-12-13.

## Contexto

O contexto de consolidação tem duas cargas de natureza oposta: consumir eventos do RabbitMQ e gravar o saldo (escrita contínua, sensível a falhas do banco e do broker) e responder consultas de saldo por HTTP (leitura, sem estado). Ambas usam a mesma `Consolidation.Infrastructure` e o mesmo banco.

O enunciado exige que a consolidação suporte picos de 50 requisições por segundo com no máximo 5% de perda, e a proposta de mensageria (§4.3) exige que o consumidor **pause** quando o banco cai e retome sozinho. Enquanto pausado, o consumidor não está pronto; a API de leitura, se o banco voltou, está.

## Decisão

Dois hosts no contexto de consolidação:

- **`CashFlow.Consolidation.Worker`**: hospeda o `EntryRecordedConsumer` como `BackgroundService`. É um host do SDK Web **só** para expor `GET /health/live`, `GET /health/ready` e `GET /health` na porta 5300; não tem endpoints de negócio. A prontidão é o estado do consumidor mais o PostgreSQL: `Consuming` pronto; `Connecting`, `Pausing`, `Paused`, `Resuming` e `Stopped` não prontos, com motivo. O check `dlq` só degrada.
- **`CashFlow.Consolidation.Api`**: só leitura, porta 5200. Prontidão depende só do PostgreSQL de consolidação.

Ambos aplicam as migrações ao subir, com advisory lock (ADR-0008), de modo que a ordem de subida não importa. Ambos compõem as mesmas dependências via `AddConsolidationPersistence`; só o Worker chama `AddConsolidationMessaging`.

## Alternativas

- **Consumidor hospedado dentro da Consolidation.Api.** Menos um processo e uma imagem. Rejeitada: a pausa do consumidor por banco fora marcaria a API como não pronta mesmo depois que o banco voltasse e ela pudesse responder; escalar consumidores escalaria réplicas HTTP sem necessidade; o desligamento gracioso do consumidor (drenar handlers por até 10 s) alongaria o deploy da API.
- **Worker com `Microsoft.NET.Sdk.Worker`, sem HTTP.** Mais enxuto. Rejeitada: o `HEALTHCHECK` do Docker e o `--wait` do Compose precisam de uma sonda, e a mesma sonda `--health-probe` dos BuildingBlocks (ADR-0012) serve a todos os hosts se todos falarem HTTP. O custo é o Kestrel ouvindo em uma porta sem rotas de negócio.
- **Uma réplica do Worker por fila ou por dia.** Não há necessidade: a fila é uma e o UPSERT é comutativo (ADR-0010), então N réplicas dividem a mesma fila sem coordenação. Verificado com dois Workers em processo (T12, T17).

## Consequências

- Três processos no Compose (etapa 5): `management-api`, `consolidation-worker`, `consolidation-api`, mais dois PostgreSQL e um RabbitMQ.
- O Worker é a única peça que escreve no banco de consolidação; a API nunca escreve.
- Enquanto o Worker está em pausa, o saldo consultado é o último conhecido, e o `/health` do Worker diz por quê.
