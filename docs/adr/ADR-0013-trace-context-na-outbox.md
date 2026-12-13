# ADR-0013: Contexto de rastreamento guardado na Outbox e propagado no cabeçalho AMQP

**Status:** Aceito. **Data:** 2026-12-13.

## Contexto

O caminho de um lançamento atravessa três processos e duas fronteiras assíncronas: a requisição HTTP grava o lançamento e o evento na Outbox; o relay, rodando fora de qualquer requisição, publica o evento no RabbitMQ; o Worker consome e grava o saldo. Sem cuidado, cada trecho vira um trace separado e a pergunta "o que aconteceu com o lançamento X" exige juntar três sistemas à mão pelo `message_id`.

O padrão W3C Trace Context resolve a segunda fronteira (publicador → consumidor) com o cabeçalho `traceparent`. A primeira fronteira (requisição → relay) é o problema: quando o relay lê a linha da Outbox, a requisição já terminou e `Activity.Current` é nulo.

## Decisão

1. A tabela `management.outbox_messages` ganha a coluna `trace_parent` (`varchar(64)`, nula para linhas antigas). O repositório grava nela o `Activity.Current.Id` da requisição, na mesma transação do lançamento e do evento.
2. O publisher abre um span de produção (`cashflow.events publish`, `ActivityKind.Producer`) **filho** do `trace_parent` guardado e grava o id desse span no cabeçalho AMQP `traceparent`. Sem span (sem assinante da fonte), o cabeçalho leva o `trace_parent` guardado, para que o consumidor ainda caia no trace certo.
3. O consumidor abre um span de consumo (`consolidation.entry-recorded process`, `ActivityKind.Consumer`) filho do `traceparent` da mensagem. Os comandos ao banco (Npgsql instrumentado) e as linhas de log do handler (Serilog com `@tr`/`@sp`) ficam debaixo dele.
4. Valores fora do formato W3C no cabeçalho são descartados: um produtor estranho não quebra o consumo nem polui os traces.

Resultado: um único trace do `POST /api/entries` ao `UPSERT` do saldo, visível em qualquer backend OTLP. O `X-Correlation-Id` continua existindo para quem fala HTTP e para os logs; o trace é a correlação técnica, o `correlation_id` é a de negócio.

## Alternativas

- **Link em vez de pai.** As convenções semânticas de mensageria admitem ligar o span de consumo ao de produção por *link*, tratando-os como traces distintos. Rejeitada: para este sistema, onde cada evento vem de exatamente uma requisição, a relação pai-filho conta a história completa em uma tela só.
- **Propagar só o `correlation_id`.** Já existia e continua; mas não é um trace: não liga spans, não dá latência por trecho e não aparece nas ferramentas de rastreamento.
- **Não guardar nada na Outbox e aceitar traces separados.** Simples, mas joga fora a principal utilidade do rastreamento distribuído neste desenho, que é justamente atravessar a Outbox.

## Consequências

- Uma migração (`0002_add_outbox_trace_parent.sql`) e um campo a mais no `OutboxMessage`. Linhas anteriores geram spans de publicação sem pai, o que é correto.
- O relay publica a partir do `trace_parent` guardado mesmo horas depois, se o broker ficou fora: o trace da requisição ganha spans com grande atraso, o que é exatamente o que se quer ver.
- O teste de integração `TracePropagationTests` prova as duas fronteiras com hosts, broker e bancos reais: o `trace-id` do POST aparece no cabeçalho da mensagem e no span de consumo.
