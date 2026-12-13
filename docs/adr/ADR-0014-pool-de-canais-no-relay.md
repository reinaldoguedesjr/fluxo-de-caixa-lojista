# ADR-0014: Relay da Outbox publica em paralelo por um pool de canais e marca o lote em um comando

**Status:** Aceito. **Data:** 2026-12-13 (etapa 7, a partir do teste de carga).

## Contexto

O relay da Outbox publicava uma mensagem por vez: `BasicPublishAsync` com confirm rastreado, espera do confirm, `UPDATE` de `published_at`, próxima mensagem. Um canal por publisher, protegido por `ChannelGate`, seguindo o guia do cliente .NET: um `IChannel` nunca é usado por mais de uma thread para publicar.

O teste de carga (CA-14, `harness/scripts/load.sh write`) mostrou o custo disso. Em uma quorum queue no Docker Desktop, o confirm leva de 10 a 25 ms no p50 e até 100 ms no p99 (`cashflow.messaging.confirm_latency`); somado ao `UPDATE`, o relay fecha em 40 a 60 mensagens por segundo. A 50 lançamentos/s, exatamente o requisito, a Outbox cresce sem parar (503 pendentes em um minuto) e o lag lançamento → saldo chega a 4,2 s no p50 e 10 s no p95 (`harness/evidence/load-write-r1-d4-antes-do-pool.log`). A gestão aceita tudo (100% de 201) e nada se perde, mas o saldo demora, e qualquer pico acima de 50/s acumula para sempre.

## Decisão

1. **Pool de canais no publisher.** `RabbitMqEventPublisher` mantém `RabbitMq:PublisherChannels` canais (padrão 8), cada um em uma vaga de uma fila em memória. Uma publicação retira uma vaga, usa só o canal dela e a devolve. Nenhum canal é partilhado entre publicações em voo: a concorrência vem de canais distintos, exatamente como o guia exige. Canais nascem sob demanda e morrem com a conexão; o timeout de publicação continua por mensagem.
2. **Lote em paralelo.** `OutboxRelay` publica o lote com `Parallel.ForEachAsync` e grau igual a `IOutboxPublisher.MaxConcurrentPublishes`. Falha do broker em qualquer mensagem interrompe o lote: as que estavam em voo terminam (confirmadas ou não), as não iniciadas voltam às pendentes sem contar tentativa, e o relay pausa como antes.
3. **Marcação em lote.** As mensagens confirmadas são marcadas em um único `UPDATE ... WHERE id = ANY(@ids)` ao fim do lote, em vez de um comando por mensagem.
4. **Ordem dentro do lote não garantida.** Com N canais em voo, a fila pode receber as mensagens de um lote fora da ordem de inserção. A consolidação é soma por dia e não depende de ordem (ADR-0010); entre lotes a ordem de reivindicação (`ORDER BY id`) continua.

## Alternativas

- **Publicar concorrentemente em um único canal.** Mais simples, e o cliente 7.x tem limitador de confirms pendentes por canal. Rejeitada: o guia oficial diz que partilhar um canal para publicação concorrente "levará a intercalação incorreta de frames" e é um requisito rígido. A proposta de mensageria (§6.2) já assumia essa regra.
- **Confirms em lote sem rastreamento por mensagem.** O cliente 7.x removeu `WaitForConfirms`; sem rastreamento não há como saber qual mensagem foi confirmada.
- **Aumentar só o `BatchSize` ou reduzir o polling.** Não muda o custo por mensagem; o gargalo é a latência serial do confirm, não a frequência do polling.
- **Aceitar o atraso.** Nada se perde e o health check expõe o backlog. Rejeitada: o requisito é 50/s, e um relay que satura em 50/s não tem folga para pico nem para recuperar atraso depois de uma pausa.

## Consequências

- Mais canais abertos por réplica da API (8 em vez de 1); irrelevante para o broker, que suporta milhares.
- Em queda do processo entre o confirm e a marcação, até um lote inteiro pode ser republicado (antes, uma mensagem). São duplicados com o mesmo `MessageId`, absorvidos pela inbox do consumidor (proposta §9.1); o teste T19 passou a admitir até um duplicado por canal em voo.
- Fila cheia com `reject-publish`: com 8 publicações em voo, o broker aceita algumas a mais antes do primeiro nack (10 a 19 observadas no T15 contra 10 a 11 antes), e mais de uma mensagem do lote pode registrar erro no mesmo ciclo.
- Resultado medido nas mesmas condições, depois da mudança (`harness/evidence/load-write-r1-d4.log`): Outbox no máximo 74 pendentes, lag lançamento → saldo de 116 ms no p50 e 617 ms no p95 (antes: 4,2 s e 10 s). Detalhes em `docs/load-test-report.md`.
