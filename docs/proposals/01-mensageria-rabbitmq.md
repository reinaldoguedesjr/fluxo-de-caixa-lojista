# Proposta técnica: mensageria com RabbitMQ.Client 7.x

**Versão:** 1.1
**Status:** arquitetura geral e uso direto do RabbitMQ.Client aprovados em 2026-12-10. Esta revisão incorpora as sete decisões finais e seis pontos de revisão solicitados; aguarda aprovação antes da implementação.
**Contexto:** desafio CashFlow (Management + Consolidation). Decisão de não usar MassTransit em [ADR-0005](../adr/ADR-0005-rabbitmq-client-direto.md).
**Versões verificadas em 2026-12-10:** RabbitMQ.Client 7.3.0 (Apache-2.0 / MPL-2.0; targets netstandard2.0 e net8.0; roda em .NET 10); broker `rabbitmq:4-management` (4.x).

---

## 0. Histórico de decisões

| # | Tema | v1.0 (proposto) | v1.1 (decidido em 2026-12-10) | Onde está |
|---|---|---|---|---|
| D1 | Delivery limit | 5 | **10** | §4.1, §5, T6 |
| D2 | Indisponibilidade de infra | Pausa do consumidor | **Aprovada**, com coordenação de handlers em andamento e comportamento com duas réplicas detalhados | §4.3, §4.5 |
| D3 | Dead-lettering | at-least-once, reject-publish, max-length 1.000.000 | **Aprovado** sem alteração | §5 |
| D4 | Prefetch / dispatch / réplicas | 16 / 4 / 2 | **Aprovados** como parâmetros iniciais, sujeitos a benchmark | §6 |
| D5 | Topologia | Tudo por argumentos de fila no código | **Exchanges, bindings e declaração básica no código; DLX, delivery limit, overflow, max-length e dead-letter-strategy por policy em `definitions.json` carregado pelo Docker Compose** | §1.2, §1.4, §5 |
| D6 | Biblioteca de asserção | FluentAssertions 7.2.2 | **Aprovado** | §10 |
| D7 | Retenção da inbox | Sem limpeza automática no desafio | **Aprovado** | §9.2 |
| D8 (2026-12-12) | Contrato do evento | Projeto `BuildingBlocks.Contracts` compartilhado (N1) | **Revertido:** contrato duplicado em `Management.Application` e `Consolidation.Application`, com teste de contrato produtor→consumidor. `BuildingBlocks.Messaging.RabbitMq` permanece. | §1.4, SDD §3.5 |
| D9 (2026-12-12) | Recuperação de conexão | Recuperação automática da biblioteca | **Alterado:** `AutomaticRecoveryEnabled = false` e um único caminho de reconexão manual por host, com backoff e jitter. Evita dois mecanismos coexistindo após uma queda. O restante de §7.2 permanece. | §7, SDD §6 |
| D10 (2026-12-12) | Persistência | EF Core | **Alterado:** Dapper + Npgsql + DbUp. Inbox com unicidade também por `entry_id`; Outbox com claim por lease (`locked_until`). | SDD §8, ADR-0008 |

Pontos de revisão solicitados na v1.1 e onde foram tratados:

| Revisão solicitada | Seção |
|---|---|
| Acesso concorrente ao `IChannel`, ack/nack com dispatch 4 | §6.2 |
| Sincronização do Publisher sob concorrência | §3.3 |
| Falhas simultâneas entre as duas réplicas de Worker | §4.5 |
| Separação de Contracts e infraestrutura RabbitMQ | §1.4 |
| Backpressure entre RabbitMQ e Outbox | §8.5 |
| Testes de recuperação e concorrência | §10.2 (T16 a T21), §10.1 |

---

## 1. Desenho da arquitetura de mensageria

### 1.1 Visão geral

```mermaid
flowchart LR
    subgraph MgmtApi["Management.Api (host)"]
        UC[RecordEntry UseCase]
        DB1[(PostgreSQL<br/>management)]
        OUT[Outbox Publisher<br/>BackgroundService]
        UC -- "1 tx: entries + outbox_messages" --> DB1
        OUT -- "SELECT ... FOR UPDATE SKIP LOCKED" --> DB1
    end

    subgraph Broker["RabbitMQ 4.x"]
        EX{{"cashflow.events<br/>(topic, durable)"}}
        Q[["consolidation.entry-recorded<br/>(quorum)<br/>policy: delivery-limit=10, DLX, at-least-once,<br/>reject-publish, max-length=1M"]]
        DLX{{"cashflow.dlx<br/>(direct, durable)"}}
        DLQ[["consolidation.entry-recorded.dlq<br/>(quorum, sem policy)"]]
        EX -- "entry.recorded.v1" --> Q
        Q -. "rejected / delivery_limit<br/>at-least-once" .-> DLX
        DLX -- "consolidation.entry-recorded.dlq" --> DLQ
    end

    subgraph Worker["Consolidation.Worker (2 réplicas)"]
        CONS[RabbitMq Consumer<br/>HostedService]
        H[ConsolidateEntry Handler]
        DB2[(PostgreSQL<br/>consolidation)]
        CONS --> H
        H -- "1 tx: processed_messages + UPSERT daily_balances" --> DB2
    end

    OUT -- "publish, mandatory=true,<br/>publisher confirms" --> EX
    Q -- "prefetch=16, ack manual, dispatch=4" --> CONS
```

### 1.2 Topologia: o que fica no código e o que fica em policy (D5)

**Declarado por código** (`CashFlowTopology.DeclareAsync`, idempotente, chamado por publisher e consumer):

| Objeto | Nome | Declaração |
|---|---|---|
| Exchange | `cashflow.events` | `topic`, durable |
| Exchange | `cashflow.dlx` | `direct`, durable |
| Queue | `consolidation.entry-recorded` | durable, **único argumento: `x-queue-type=quorum`** |
| Queue | `consolidation.entry-recorded.dlq` | durable, `x-queue-type=quorum` |
| Binding | `cashflow.events` → `consolidation.entry-recorded` | routing key `entry.recorded.v1` |
| Binding | `cashflow.dlx` → `consolidation.entry-recorded.dlq` | routing key `consolidation.entry-recorded.dlq` |

Por que `x-queue-type` fica no código: a documentação de policies diz que o tipo de fila é fixado na declaração e **não pode** ser definido por policy.

**Provisionado por policy** (`deploy/rabbitmq/definitions.json`, importado no boot do container):

```json
{
  "rabbit_version": "4.1.0",
  "vhosts": [{ "name": "/" }],
  "users": [{
    "name": "cashflow",
    "password_hash": "<gerado por harness/scripts/rabbitmq-hash-password>",
    "hashing_algorithm": "rabbit_password_hashing_sha256",
    "tags": ["administrator"]
  }],
  "permissions": [{ "user": "cashflow", "vhost": "/", "configure": ".*", "write": ".*", "read": ".*" }],
  "policies": [{
    "vhost": "/",
    "name": "consolidation-entry-recorded-work",
    "pattern": "^consolidation\\.entry-recorded$",
    "apply-to": "quorum_queues",
    "priority": 10,
    "definition": {
      "delivery-limit": 10,
      "dead-letter-exchange": "cashflow.dlx",
      "dead-letter-routing-key": "consolidation.entry-recorded.dlq",
      "dead-letter-strategy": "at-least-once",
      "overflow": "reject-publish",
      "max-length": 1000000
    }
  }]
}
```

```ini
# deploy/rabbitmq/rabbitmq.conf
definitions.import_backend = local_filesystem
definitions.local.path = /etc/rabbitmq/definitions.json
definitions.skip_if_unchanged = true
```

Regras e pegadinhas documentadas, todas verificadas:

1. **Uma policy por fila.** O broker aplica no máximo uma policy a cada fila; a de maior prioridade vence. Logo a policy da fila de trabalho precisa conter **todas** as chaves. A DLQ **não** pode casar com esse padrão, senão herdaria delivery-limit e DLX apontando para ela mesma. Por isso o padrão é ancorado: `^consolidation\.entry-recorded$`.
2. **Precedência.** Quando argumento de declaração e policy definem a mesma chave, o argumento vence, exceto `overflow` em quorum queue, onde a policy vence. Como o código declara apenas `x-queue-type`, não há conflito.
3. **Usuário e vhost.** Importar definições em um nó limpo **não cria** o vhost e o usuário padrão. O arquivo traz `vhosts`, `users` e `permissions`. A credencial é de desenvolvimento, documentada como tal; o hash é gerado por script e a senha em claro vive em `.env` (fora do repositório, com `.env.example` versionado).
4. **Volume persistente.** A importação no boot não sobrescreve objetos já existentes. Se `definitions.json` mudar com volume persistido, reaplicar com `harness/scripts/rabbitmq-apply-definitions` (`rabbitmqctl import_definitions` dentro do container). O smoke test verifica a policy efetiva, não a declarada.
5. **Risco aceito de D5.** Se alguém subir o broker sem o arquivo, a fila nasce com delivery-limit padrão 20 e **sem DLX**, e mensagens que excederem o limite serão **descartadas**. Mitigações: (a) o Compose é a única forma documentada de subir o ambiente; (b) `harness/scripts/smoke` consulta `GET /api/queues/%2F/consolidation.entry-recorded` e falha se `effective_policy_definition` não contiver `dead-letter-exchange`; (c) health check `topology` no Worker, opcional e configurável, faz a mesma consulta e reporta `Degraded`. Alternativa não adotada, registrada no ADR: manter `x-dead-letter-exchange` e `x-dead-letter-routing-key` também como argumentos de declaração, já que argumento vence policy sem erro de precondição.
6. **Declaração divergente.** Dois declarantes com argumentos diferentes para a mesma fila recebem `PRECONDITION_FAILED` e o canal fecha. Com um único argumento no código, em um único lugar, o risco cai para o mínimo. Cenário T13 cobre.

### 1.3 Contrato do evento

```csharp
// BuildingBlocks/Contracts/Events/EntryRecordedV1.cs
public sealed record EntryRecordedV1(
    Guid EventId,          // = outbox_messages.id = MessageId AMQP; chave de idempotência
    Guid EntryId,
    decimal Amount,        // sempre positivo
    EntryType Type,        // Credit | Debit
    DateOnly BusinessDate, // dia financeiro já resolvido pela Management
    DateTimeOffset OccurredAt);

// BuildingBlocks/Contracts/Events/EventNames.cs
public static class EventNames
{
    public const string EntryRecordedV1 = "entry.recorded.v1";   // nome lógico, usado como routing key pela infra
}
```

Propriedades AMQP em toda publicação (preenchidas pela infra, nunca pelo Application):

| Propriedade | Valor | Uso |
|---|---|---|
| `MessageId` | `EventId` | Idempotência no consumidor e correlação nos logs do broker |
| `Type` | `EntryRecorded` | Dispatch sem desserializar o corpo |
| `ContentType` | `application/json` | Serialização com `System.Text.Json` source-generated |
| `DeliveryMode` | `Persistent` | Quorum queue já é persistente; declarado por portabilidade |
| `Timestamp` | `OccurredAt` em epoch | Idade da mensagem nas métricas |
| `CorrelationId` | `EntryId` | Rastreio do lançamento ponta a ponta |
| Header `traceparent` | W3C trace context | Propagação de trace para OpenTelemetry |
| Header `x-event-version` | `1` | Redundante com o routing key; útil em DLQ e ferramentas |

Pegadinha conhecida: headers string chegam ao consumidor como `byte[]`. `AmqpHeaders.GetString()` encapsula.

### 1.4 Separação entre Contracts e infraestrutura RabbitMQ (revisão solicitada)

Na v1.0, `CashFlowTopology` estava em `BuildingBlocks/Contracts`. Isso vazava RabbitMQ para um projeto que Application referencia. Corrigido:

```
src/BuildingBlocks/
  Contracts/                      -- ZERO dependência de transporte
    Events/EntryRecordedV1.cs
    Events/EventNames.cs
    Events/EntryType.cs
  Messaging.RabbitMq/             -- infraestrutura compartilhada; referencia RabbitMQ.Client
    CashFlowTopology.cs           -- nomes de exchange/fila/binding + DeclareAsync
    RabbitMqConnection.cs         -- IConnection singleton com retry de startup
    RabbitMqOptions.cs
    ChannelGate.cs                -- exclusão mútua por canal (§6.2)
    EventSerializer.cs            -- STJ source-gen
    AmqpHeaders.cs
    FailureClassification/        -- FailureKind, IFailureClassifier (classificação genérica)

src/Management/
  Management.Application/Ports/IEventPublisher.cs        -- porta: PublishAsync(OutboxMessage)
  Management.Infrastructure/Messaging/RabbitMqEventPublisher.cs
  Management.Infrastructure/Outbox/OutboxPublisherService.cs

src/Consolidation/
  Consolidation.Application/UseCases/ConsolidateEntry/   -- handler puro; recebe EntryRecordedV1
  Consolidation.Infrastructure/Messaging/RabbitMqConsumerService.cs
  Consolidation.Infrastructure/Messaging/ConsumerCircuit.cs
  Consolidation.Infrastructure/Messaging/PostgresFailureClassifier.cs   -- conhece Npgsql
```

Regras, verificadas por testes de arquitetura (NetArchTest):

- `*.Domain` e `*.Application` não referenciam `RabbitMQ.Client` nem `BuildingBlocks.Messaging.RabbitMq`.
- `BuildingBlocks.Contracts` não referencia nada além do BCL.
- Apenas `*.Infrastructure` e os hosts (`*.Api`, `*.Worker`) referenciam `BuildingBlocks.Messaging.RabbitMq`.
- Routing key é derivada de `EventNames` pela infra; Application conhece o nome lógico do evento, não o conceito de routing key.

Avaliação do custo: um projeto a mais (`Messaging.RabbitMq`). Alternativa de duplicar o código de conexão e topologia em cada `Infrastructure` foi rejeitada porque a topologia precisa ser **idêntica** nos dois lados, e um único lugar é a melhor garantia disso.

---

## 2. Implementação proposta: Publisher e Consumer

### 2.1 Publisher (trecho)

```csharp
public sealed class RabbitMqEventPublisher : IEventPublisher, IAsyncDisposable
{
    private readonly RabbitMqConnection _connection;
    private readonly SemaphoreSlim _gate = new(1, 1);   // §3.3: exclusão mútua obrigatória para publicar
    private IChannel? _channel;

    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_opts.PublishTimeout);                      // §3.2: 10 s; protege contra connection.blocked

        await _gate.WaitAsync(timeout.Token);
        try
        {
            var channel = await GetOrCreateChannelAsync(timeout.Token);
            var props = BuildProperties(message);

            // Completa quando o broker confirma (basic.ack).
            // Lança PublishException em nack (IsReturn=false) ou basic.return (IsReturn=true).
            await channel.BasicPublishAsync(
                exchange: CashFlowTopology.EventsExchange,
                routingKey: message.RoutingKey,
                mandatory: true,
                basicProperties: props,
                body: message.Payload,
                cancellationToken: timeout.Token);
        }
        finally { _gate.Release(); }
    }

    private async ValueTask<IChannel> GetOrCreateChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;
        if (_channel is not null) await _channel.DisposeAsync();        // canal fechado por erro não é recuperado pela lib (§7.2)

        var conn = await _connection.GetAsync(ct);
        _channel = await conn.CreateChannelAsync(new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true), ct);
        _channel.BasicReturnAsync    += (_, e) => { _log.Returned(e.ReplyText, e.RoutingKey); return Task.CompletedTask; };
        _channel.ChannelShutdownAsync += (_, e) => { _log.ChannelShutdown(e.ReplyCode, e.ReplyText); return Task.CompletedTask; };
        await CashFlowTopology.DeclareAsync(_channel, ct);
        return _channel;
    }
}
```

### 2.2 Consumer (trecho)

```csharp
public sealed class RabbitMqConsumerService : BackgroundService
{
    private readonly ChannelGate _ackGate = new();          // §6.2: exclusão mútua para ack/nack
    private readonly InFlightTracker _inFlight = new();     // §4.3: contagem de handlers em andamento
    private IChannel? _channel;
    private string? _consumerTag;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var conn = await _connection.GetAsync(ct);                               // retry de startup dentro (§7.2)
        conn.RecoverySucceededAsync             += OnRecoverySucceededAsync;
        conn.ConnectionRecoveryErrorAsync       += OnRecoveryErrorAsync;
        conn.ConsumerTagChangeAfterRecoveryAsync += (_, e) => { if (e.TagBefore == _consumerTag) _consumerTag = e.TagAfter; return Task.CompletedTask; };

        await OpenChannelAndConsumeAsync(ct);
        await _circuit.RunAsync(this, ct);                                       // loop de estado Consuming/Paused (§4.3)
    }

    private async Task OpenChannelAndConsumeAsync(CancellationToken ct)
    {
        var conn = await _connection.GetAsync(ct);
        _channel = await conn.CreateChannelAsync(new CreateChannelOptions(
            publisherConfirmationsEnabled: false,
            publisherConfirmationTrackingEnabled: false,
            consumerDispatchConcurrency: _opts.DispatchConcurrency), ct);        // 4
        _channel.ChannelShutdownAsync += OnChannelShutdownAsync;                  // §7.2: recria canal se fechado por erro
        await CashFlowTopology.DeclareAsync(_channel, ct);
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _opts.Prefetch, global: false, ct);   // 16

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += OnReceivedAsync;
        _consumerTag = await _channel.BasicConsumeAsync(CashFlowTopology.EntryRecordedQueue, autoAck: false, consumer, ct);
    }

    private async Task OnReceivedAsync(object sender, BasicDeliverEventArgs ea)
    {
        var ct = _stoppingCts.Token;
        using var _ = _inFlight.Track();
        using var activity = _tracing.StartConsume(ea);
        var outcome = Outcome.None;                                              // garante exatamente 1 ack/nack por entrega

        if (_circuit.IsPaused)                                                   // §4.3: entrega já estava no buffer de prefetch
        {
            await _ackGate.NackAsync(_channel!, ea.DeliveryTag, requeue: true, ct);
            return;
        }

        try
        {
            var evt = _serializer.Deserialize<EntryRecordedV1>(ea);              // falha => PoisonMessageException
            await _retry.ExecuteAsync(ct2 => _handler.HandleAsync(evt, ct2), ct); // retry em processo (§4.1)
            outcome = Outcome.Ack;
        }
        catch (Exception ex) when (ct.IsCancellationRequested) { _log.ShutdownDuringHandle(ex); return; }   // sem ack/nack: broker reenfileira
        catch (Exception ex)
        {
            outcome = _classifier.Classify(ex) switch
            {
                FailureKind.Poison             => Outcome.NackToDlq,
                FailureKind.InfrastructureDown => Outcome.NackRequeueAndPause,
                _ /* Transient esgotado */     => Outcome.NackRequeueAndPause
            };
            _log.HandleFailed(ea.BasicProperties.MessageId, outcome, ex);
        }

        switch (outcome)
        {
            case Outcome.Ack:                 await _ackGate.AckAsync(_channel!, ea.DeliveryTag, ct); break;
            case Outcome.NackToDlq:           await _ackGate.NackAsync(_channel!, ea.DeliveryTag, requeue: false, ct); break;
            case Outcome.NackRequeueAndPause: await _ackGate.NackAsync(_channel!, ea.DeliveryTag, requeue: true, ct);
                                              _circuit.Trip(); break;            // idempotente; primeiro a chamar vence (§4.3)
        }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await CancelConsumerAsync(ct);                                           // broker para de entregar
        await _inFlight.WaitUntilDrainedAsync(TimeSpan.FromSeconds(10), ct);     // handlers em curso terminam e confirmam
        await base.StopAsync(ct);
    }
}
```

O `ConsolidateEntry Handler` é um caso de uso de `Consolidation.Application`. O consumer traduz AMQP para o caso de uso e nada mais.

---

## 3. Estratégia de Publisher Confirms

### 3.1 Decisão

Confirms ativados com tracking da biblioteca e `mandatory: true` em toda publicação.

| Mecanismo | O que garante | Sem ele |
|---|---|---|
| `basic.ack` do broker | Quorum queue: um quórum de réplicas aceitou. Fila durável clássica: gravado em disco. | Outbox marcaria como publicado algo que o broker nunca aceitou. |
| `mandatory: true` | Sem fila ligada ao routing key, o broker devolve `basic.return` e a biblioteca lança `PublishException(IsReturn = true)`. | Mensagem roteada para o nada recebe ack e desaparece. Erro mais comum em topologia declarada por código. |
| Tracking da biblioteca | `await BasicPublishAsync` só completa com ack; nack ou return viram exceção; a biblioteca correlaciona returns pelo header de sequência. | Implementar rastreamento de sequence number manualmente. |
| Rate limiter padrão | Até 128 confirmações pendentes antes de throttle. | Suficiente para 50/s. Configurável. |

### 3.2 Timeout por publicação (novo na v1.1)

Quando o broker entra em alarme de memória ou disco, ele **bloqueia** a conexão: não há erro, o `basic.ack` simplesmente não chega e `await BasicPublishAsync` fica pendente. Sem timeout, o Outbox Publisher travaria indefinidamente. Decisão: `PublishTimeout = 10 s` via `CancellationTokenSource.CancelAfter`; `OperationCanceledException` sem cancelamento do host é classificada como **backpressure do broker** (§8.5). Adicionalmente, `IConnection.ConnectionBlockedAsync` / `ConnectionUnblockedAsync` alimentam uma flag que faz o publisher nem tentar enquanto bloqueado.

### 3.3 Sincronização do Publisher (revisão solicitada)

Fato verificado no guia oficial do cliente .NET: compartilhar um `IChannel` entre threads que publicam é um **requisito rígido de exclusão mútua**; a violação causa interleaving de frames inválido no protocolo e exceções em nível de conexão.

Decisões:

1. **Um canal de publicação por `RabbitMqEventPublisher`, protegido por `SemaphoreSlim(1,1)`** que envolve a obtenção do canal e o `BasicPublishAsync` completo, inclusive a espera do confirm. Isso serializa publicações e é correto por construção.
2. **Hoje só existe um chamador:** o `OutboxPublisherService`, um `BackgroundService` por host, com loop sequencial. O semáforo é defesa em profundidade para o caso de um segundo chamador surgir, não o mecanismo primário.
3. **Nunca publicar pelo canal do consumidor.** O Worker não publica nada nesta proposta. Se vier a publicar (ex.: evento `DayConsolidated`), ganha seu próprio `RabbitMqEventPublisher` com canal próprio.
4. **Throughput sob serialização:** 1 confirm em voo por vez. A 50 eventos/s com confirm em poucos ms sobra capacidade. Se o benchmark mostrar gargalo, a evolução é um **pool de N canais**, cada um com seu semáforo, com publicação paralela por canal; não é paralelizar sobre um canal.
5. **Múltiplas réplicas da Management API:** cada réplica tem seu publisher e seu canal. A coordenação é no banco, por `FOR UPDATE SKIP LOCKED` (§8.3).

Semântica resultante: `await PublishAsync` retornou → broker aceitou → `UPDATE outbox_messages SET published_at = now()`. Exceção → linha permanece pendente com `attempts + 1`, `last_error`, `next_attempt_at`. A janela "publicado mas não marcado" é o duplicado que §9 absorve.

---

## 4. Estratégia de ACK / NACK, retry e DLQ

### 4.1 Classificação de falhas

| Tipo | Exemplos | Ação | DLQ? |
|---|---|---|---|
| **Poison** | JSON inválido, versão desconhecida, invariante de domínio violada (`Amount <= 0`), `MessageId` ausente | `nack(requeue: false)` imediato. Repetir não muda o resultado. | Sim, `x-death.reason = rejected` |
| **Transient** | Timeout de comando, deadlock (`40P01`), serialization failure (`40001`), `NpgsqlException.IsTransient` | Retry em processo: 3 tentativas (200 ms, 1 s, 3 s) + jitter, mensagem unacked durante o retry. Esgotou → tratar como `InfrastructureDown`. | Não |
| **InfrastructureDown** | Conexão recusada ao PostgreSQL, probe falhando, transientes esgotados | `nack(requeue: true)` + **pausa do consumidor** (§4.3). A mensagem não é culpada. | Não |
| **Commit ambíguo** | Conexão caiu entre `COMMIT` enviado e resposta recebida | Classificado como `Transient`/`InfrastructureDown`, **nunca** como Poison. Na redelivery, `processed_messages` decide se já foi aplicado. | Não |
| **Crash do processo** | Exceção não tratada, OOM, `kill -9` | Broker reenfileira o unacked e incrementa `x-delivery-count`. | Após **10** redeliveries, `x-death.reason = delivery_limit` |

Fato que molda o desenho: a partir do RabbitMQ 4.3, `basic.nack` com `requeue=true` **não** incrementa `x-delivery-count`; só `basic.reject`, queda do consumidor e perda de conexão incrementam. Portanto o retry de aplicação não se apoia no delivery-limit, que fica como rede de segurança contra crash loop.

### 4.2 Por que não uma fila de retry com TTL

Mantido da v1.0: exigiria republicação a partir do consumidor, com uma segunda janela de duplicação; a única dependência do consumidor é o PostgreSQL de consolidação, e pausar o consumo é mais correto do que espalhar mensagens em filas de espera. Fica como evolução caso surja dependência externa intermitente.

### 4.3 Pausa do consumidor: coordenação com handlers em andamento (D2, revisado)

Estado por réplica, protegido por `Interlocked`/lock interno:

```
Consuming ──Trip()──> Pausing ──(BasicCancel + drenagem)──> Paused(backoff) ──probe OK──> Resuming ──BasicConsume──> Consuming
                                                                 │ probe falha
                                                                 └──────> Paused(backoff × 2, máx 30 s, jitter ±20%)
```

Sequência exata quando um handler detecta `InfrastructureDown` com dispatch 4 e prefetch 16:

1. **O handler que falhou** faz `nack(requeue: true)` da sua entrega e chama `Trip()`. `Trip()` é idempotente: a primeira chamada muda `Consuming → Pausing` e retorna `true`; as demais retornam `false` e não fazem nada além do seu próprio nack.
2. **`Pausing`:** o circuito chama `BasicCancelAsync(consumerTag)`. O broker para de enviar novas entregas. Isso **não** fecha o canal; acks e nacks continuam válidos.
3. **Os outros até 3 handlers em andamento** terminam o que estavam fazendo. Se tiveram sucesso, `ack` normal (o trabalho foi feito, não há motivo para desfazer). Se falharam com infra, `nack(requeue: true)` e `Trip()` sem efeito. Isso é intencional: um handler que já commitou no PostgreSQL **precisa** confirmar, senão a mensagem volta e vira duplicado, que a inbox absorve, mas é trabalho inútil.
4. **As até 12 entregas já no buffer de prefetch do cliente** continuam sendo despachadas para `OnReceivedAsync` mesmo após o `basic.cancel-ok`, porque já saíram do broker. O guard `if (_circuit.IsPaused)` no início do handler faz `nack(requeue: true)` imediato, sem tocar no banco. Em 4.3+ esses nacks não incrementam `x-delivery-count`. Em brokers anteriores incrementariam uma vez por pausa; com limite 10 isso é tolerável e documentado.
5. **`Paused`:** o circuito aguarda `_inFlight` chegar a zero, atualiza health para `Unhealthy("consumer paused: <motivo>")` e inicia o loop de probe. O probe é `SELECT 1` no banco de consolidação com timeout de 2 s, usando uma conexão fora do pool do EF para não herdar conexões mortas.
6. **`Resuming`:** com probe OK, verifica `_channel.IsOpen`; se o canal caiu durante a pausa, recria via `OpenChannelAndConsumeAsync`; senão, apenas `BasicConsumeAsync` com o mesmo `AsyncEventingBasicConsumer`. Novo `consumerTag` é armazenado.
7. **Meia-abertura:** o backoff **não** é zerado ao retomar. Zera após 5 mensagens consecutivas com sucesso ou 60 s em `Consuming`. Se a primeira mensagem após retomar falhar com infra, a próxima pausa parte do último backoff, não de 1 s. Evita oscilação com banco que "pisca".
8. **Interação com recuperação de conexão da biblioteca:** se a conexão cair enquanto `Consuming`, a biblioteca recria canal e consumidor sozinha (topology recovery); `ConsumerTagChangeAfterRecoveryAsync` atualiza nosso tag. Se cair enquanto `Paused`, não há consumidor ativo para a biblioteca recriar; o próprio `Resuming` cuida. Se cair durante `Pausing`, o `BasicCancelAsync` lança; tratamos como já cancelado, porque o canal morreu e o broker reenfileirou tudo.

Efeito para a demonstração: PostgreSQL de consolidação derrubado → fila acumula, Worker loga `paused`, Management continua respondendo 201 → PostgreSQL volta → Worker retoma e drena. Zero mensagens em DLQ. Cenários T7, T16, T17.

### 4.4 DLQ: o que fica e como volta

- Toda mensagem na DLQ carrega `x-death[]` (fila de origem, motivo, contagem, hora), `x-first-death-reason`, nossos `MessageId`/`CorrelationId`. Logs do Worker registram o mesmo `MessageId` no nack.
- Reprocessamento: `harness/scripts/dlq-replay` move mensagens da DLQ para `cashflow.events` via Management API (shovel dinâmico) ou `rabbitmqadmin`. Consumidor idempotente torna o replay seguro.
- Alerta: `dlq_depth` via Management API no health check. DLQ > 0 por mais de N minutos é `Degraded`.

### 4.5 Falhas simultâneas entre as duas réplicas (revisão solicitada)

Não há coordenação entre réplicas por desenho. A fila é o único ponto de coordenação e o banco é o único ponto de verdade. Cada cenário abaixo foi avaliado contra isso:

| Cenário | O que acontece | Garantia | Teste |
|---|---|---|---|
| **A. Mesma mensagem nas duas réplicas** (redelivery após queda de uma) | Ambas iniciam transação; a segunda `INSERT processed_messages` bloqueia até a primeira commitar e falha por unicidade → rollback → ack. | Efeito único. | T3, T10 |
| **B. Ambas caem** (deploy ruim, OOM no nó) | Tudo unacked volta à fila com `x-delivery-count + 1`. Ao subirem, reprocessam. Mensagem que derrubar ambas repetidamente chega a 10 e vai para a DLQ. | Nenhuma perda; poison isolado. | T6 |
| **C. Ambas pausam** (PostgreSQL de consolidação fora) | Cada uma trip e pausa independentemente; probes com jitter evitam sincronia; ao voltar, cada uma retoma sozinha. Pico de retomada: 2 × 16 mensagens simultâneas no banco. | Fila acumula; zero DLQ. | T17 |
| **D. Uma saudável, outra em crash loop** (ex.: réplica com configuração quebrada) | A ruim recebe lotes, cai, tudo volta com delivery-count +1; a boa processa normalmente. Uma mensagem só chega a 10 se cair na ruim 10 vezes seguidas: com distribuição round-robin, improvável, e ainda assim cai na DLQ em vez de ser perdida. | Degradação, não falha. | T18 |
| **E. Uma com pool de conexões envenenado, outra OK** | A envenenada pausa; a OK processa tudo. Retomada da envenenada ocorre quando o probe (fora do pool) e o pool (`ClearPool` ao retomar) se recuperam. | Throughput cai pela metade temporariamente. | T17 (variante) |
| **F. Partição parcial de rede**: réplica commitou, perdeu a conexão antes de receber o OK do banco | Handler vê exceção, classifica como infra, nack-requeue, pausa. Redelivery (nesta ou na outra réplica) encontra `processed_messages` preenchido → ack. | Efeito único. | T10, T16 |
| **G. Ambas perdem o broker** | Biblioteca recupera conexão e consumidores nas duas. Mensagens em voo reenfileiradas. Handlers que commitaram e não conseguiram ack geram duplicatas absorvidas. | Nenhuma perda. | T9 |
| **H. Thundering herd ao retomar** | 2 réplicas × 4 handlers = 8 UPSERTs concorrentes, mais provavelmente na mesma linha `daily_balances` do dia corrente. Lock de linha serializa em poucos ms. | Aceitável a 50/s; medido no benchmark. | T12, carga |

Conclusão: nenhum dos cenários exige lock distribuído, líder ou coordenação explícita. O par **inbox com PK + UPSERT atômico na mesma transação** resolve todos. Adicionar coordenação seria complexidade sem benefício, o que o guia proíbe.

---

## 5. Quorum queues e delivery limit: avaliação de necessidade real

| Configuração | Onde | Decisão | Necessidade real |
|---|---|---|---|
| `x-queue-type=quorum` | Argumento de declaração (único possível) | Sim | Classic mirrored foram removidas no 4.0; `x-delivery-count`, delivery-limit e at-least-once dead-lettering só existem em quorum. Com 1 nó, Raft roda com 1 membro: sem replicação, mas com todos os recursos acima. |
| `delivery-limit = 10` (D1) | Policy | Sim | Padrão 20. 10 mantém proteção contra crash loop com metade do custo e fica explícito. Em 4.3+ só crashes e perdas de conexão contam, então 10 crashes reais da mesma mensagem é um sinal inequívoco de poison. |
| `dead-letter-exchange` + `dead-letter-routing-key` | Policy | Sim | Sem DLX, mensagem que excede o limite é **descartada**. Inaceitável para dado financeiro. Risco de policy ausente tratado em §1.2 item 5. |
| `dead-letter-strategy = at-least-once` (D3) | Policy | Sim | Padrão `at-most-once` pode perder a mensagem a caminho da DLQ em reinício do broker. Exige `overflow = reject-publish` e feature flag `stream_queue` (habilitada por padrão desde 3.9; smoke test confere). |
| `overflow = reject-publish` + `max-length = 1.000.000` (D3) | Policy | Sim | Pré-requisito do at-least-once. Fila cheia → publisher recebe nack → Outbox mantém pendente. Backpressure correto em vez de `drop-head`. Nota: para `overflow` a policy vence o argumento, o que reforça colocá-lo na policy. |
| `message-ttl` | — | Não | Lançamento financeiro não expira. |
| Prioridades | — | Não | Sem caso de uso. |

Quorum queues não suportam filas não duráveis, exclusivas, server-named nem QoS global. Nenhuma aparece no desenho.

**Ordenação:** com `ConsumerDispatchConcurrency > 1` ou N réplicas não há ordem. O domínio tolera porque consolidação diária é soma, comutativa e associativa. Premissa registrada no SDD.

---

## 6. Prefetch e controle de concorrência

### 6.1 Parâmetros (D4)

| Parâmetro | Inicial | Configuração | Justificativa |
|---|---|---|---|
| `prefetchCount` por consumidor | 16 | `Messaging:Prefetch` | Buffer suficiente para o dispatcher não ociar entre acks. RabbitMQ documenta 100–300 como ótimo de throughput bruto, mas aqui o gargalo é o UPSERT; prefetch alto só aumenta a cauda de redelivery em queda. |
| `ConsumerDispatchConcurrency` | 4 | `Messaging:DispatchConcurrency` | Handlers paralelos por réplica. UPSERT de 5–10 ms → centenas/s por réplica. |
| Réplicas do Worker | 2 | `docker compose up --scale consolidation-worker=N` | Prova escala de consumo independente da API e exercita concorrência real entre processos. |
| QoS global | Não | — | Descontinuado e desabilitado por padrão no 4.3. |

Sujeitos a benchmark: o relatório de carga registra p50/p95/p99 do lag lançamento→saldo para 1 e 2 réplicas e para dispatch 1, 4 e 8.

### 6.2 Segurança de acesso concorrente ao canal (revisão solicitada)

Fatos verificados no guia oficial do cliente .NET:

- Compartilhar `IChannel` entre threads deve ser evitado; para consumidores multi-thread, operações de ack **devem** usar exclusão mútua sobre o canal compartilhado.
- Com dispatch concorrente, confirmar mais de uma entrega por vez (`multiple: true`) pode gerar **double acknowledgement**, que é erro de protocolo. Orientação: confirmar uma entrega por vez.
- Callbacks de consumidor podem chamar operações no mesmo canal (`BasicCancelAsync`, `QueueDeclareAsync`) sem deadlock.
- Após recuperação de conexão, delivery tags são ajustados e acks com tags obsoletas **não** são enviados.

Decisões:

1. **Um canal por `RabbitMqConsumerService`**, exclusivamente para consumo. Nenhuma publicação nele.
2. **`ChannelGate`**: `SemaphoreSlim(1,1)` por canal envolvendo `BasicAckAsync` e `BasicNackAsync`. Os 4 handlers concorrentes processam em paralelo (a parte cara, o banco) e serializam apenas o ack/nack (microssegundos). Custo de contenção desprezível.
3. **`multiple: false` sempre.** Nunca ack em lote.
4. **Exatamente um desfecho por entrega.** O `outcome` local no handler garante um único ack ou nack por `deliveryTag`. Exceção dentro do próprio ack (canal fechado) é logada e engolida: o broker já reenfileirou.
5. **`BasicCancelAsync` a partir do circuito**, não de dentro de um handler, para manter o ciclo de vida do consumidor em um só lugar; o guia confirma que seria seguro, mas a clareza vale mais.
6. **Delivery tag é por canal.** Se o canal for recriado (§7.2), tags antigos são inválidos. O `InFlightTracker` descarta desfechos de entregas cujo canal não é mais o atual; o broker já cuidou delas.

### 6.3 Onde mora a segurança da concorrência de dados

No banco, não no consumer:

1. `INSERT INTO processed_messages (message_id, consumer) VALUES (@id, @consumer)`, PK em `message_id`.
2. `INSERT INTO daily_balances (...) VALUES (...) ON CONFLICT (business_date) DO UPDATE SET total_credits = daily_balances.total_credits + EXCLUDED.total_credits, total_debits = ..., entries_count = daily_balances.entries_count + 1, updated_at = now()`.
3. Mesma transação, `READ COMMITTED`.

Sem lock otimista, sem `SELECT ... FOR UPDATE` no saldo. O UPSERT é atômico por linha; a PK da inbox serializa duplicatas.

---

## 7. Reconexão e recuperação de conexão

> **Nota D9 (2026-12-12):** esta seção descreve a recuperação automática da biblioteca, que foi a base da v1.1. A decisão final é `AutomaticRecoveryEnabled = false` com reconexão manual: o consumer aguarda `ChannelShutdownAsync`, descarta conexão e canal, espera backoff com jitter e refaz conexão, topologia, QoS e consumo; o publisher recria conexão e canal sob demanda no próximo tick do relay. As lacunas de §7.2 continuam válidas e passam a ser cobertas pelo mesmo caminho único. A tabela abaixo fica como registro do que a biblioteca faria e do motivo de não dependermos dela.

### 7.1 O que a biblioteca faz sozinha

Com `AutomaticRecoveryEnabled = true` e `TopologyRecoveryEnabled = true` (ambos padrão):

- Reconecta após perda de rede a cada `NetworkRecoveryInterval` (padrão 5 s; mantido).
- Reabre canais, restaura QoS e configuração de confirms, redeclara exchanges, filas, bindings e **consumidores** ativos. `consumerTag` pode mudar; `ConsumerTagChangeAfterRecoveryAsync` informa.
- `RecoverySucceededAsync` e `ConnectionRecoveryErrorAsync` para log e métricas.
- Orientação do guia: com topology recovery ativa, **não** tentar recuperar consumidores manualmente após queda de conexão. Nosso `Resuming` só age quando **nós** cancelamos o consumidor (pausa), nunca em resposta a queda de conexão.

### 7.2 O que a biblioteca não faz e nós cobrimos

| Lacuna (verificada no guia) | Tratamento |
|---|---|
| Falha na **conexão inicial**: "automatic connection recovery won't kick in" | `RabbitMqConnection.GetAsync` com backoff exponencial e jitter (1 s → 30 s, sem limite). Host sobe com broker fora; health `Unhealthy` até conectar. Permite `compose up` sem ordem de inicialização. |
| **Exceções de canal** não disparam recuperação; **canais fechados não são recuperados** mesmo após a conexão voltar | `ChannelShutdownAsync` com `ReplyCode != 200` e conexão aberta → log com `ReplyCode`/`ReplyText`, recriação do canal e, no consumer, novo `BasicConsumeAsync`. Backoff para não entrar em loop quente se a causa persistir (ex.: `PRECONDITION_FAILED` por declaração divergente). Cenário T13. |
| Publicação com conexão em recuperação é **rejeitada com exceção**; nada é bufferizado | Outbox trata como falha de tentativa: linha pendente, próximo tick. Sem fila em memória. |
| Mensagens em voo quando a conexão cai | Broker reenfileira o unacked. Handler pode ter commitado e o ack falhar → redelivery com `redelivered = true` → `processed_messages` absorve. |
| Acks com delivery tag obsoleto após recuperação não são enviados | Tratado como "broker já reenfileirou"; `InFlightTracker` descarta. |
| Conexão **bloqueada** por alarme de memória/disco | `ConnectionBlockedAsync`/`UnblockedAsync` logados e expostos como métrica; publisher pausa (§3.2, §8.5). |
| Heartbeat | `RequestedHeartbeat = 30 s` para detectar conexões mortas atrás de NAT mais rápido que o padrão de 60 s. |
| Identificação | `ClientProvidedName = "management-api"` / `"consolidation-worker-{hostname}"`. Visível na UI; útil na demonstração. |

### 7.3 Health checks

- `rabbitmq`: `connection.IsOpen`; no Worker, estado do `ConsumerCircuit`. `Degraded` em recuperação, `Unhealthy` após N s sem conexão ou em `Paused`.
- `outbox` (Management): `Degraded` se a mensagem pendente mais antiga tem mais de 60 s; `Unhealthy` acima de 5 min.
- `dlq` (Worker): `Degraded` se `dlq_depth > 0`.
- `topology` (Worker, opcional): verifica `effective_policy_definition` da fila via Management API (§1.2 item 5).

### 7.4 Desligamento gracioso

1. `BasicCancelAsync(consumerTag)`: broker para de entregar.
2. Aguarda `_inFlight` até 10 s (`HostOptions.ShutdownTimeout = 15 s`).
3. Fecha canal e conexão. O que não foi confirmado volta à fila.

---

## 8. Integração com Transactional Outbox

### 8.1 Esquema

```sql
CREATE TABLE outbox_messages (
    id              uuid PRIMARY KEY,
    type            text        NOT NULL,
    routing_key     text        NOT NULL,
    correlation_id  text        NOT NULL,
    payload         jsonb       NOT NULL,
    occurred_at     timestamptz NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    published_at    timestamptz NULL,
    attempts        int         NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    last_error      text        NULL
);
CREATE INDEX ix_outbox_pending ON outbox_messages (next_attempt_at) WHERE published_at IS NULL;
```

### 8.2 Escrita (caso de uso RecordEntry)

```csharp
await using var tx = await _db.Database.BeginTransactionAsync(ct);
_db.Entries.Add(entry);
_db.OutboxMessages.Add(OutboxMessage.From(new EntryRecordedV1(...)));   // mesma transação
await _db.SaveChangesAsync(ct);
await tx.CommitAsync(ct);
_wakeUp.Signal();   // acorda o publisher deste processo; polling é o fallback
```

Commit falhou → nem lançamento nem evento. Commit OK → o evento **vai** ser publicado, eventualmente.

### 8.3 Leitura e publicação (OutboxPublisherService)

```
loop até cancelamento:
    se publisher em PausaPorBackpressure: aguarda backoff do publisher (§8.5) e continua
    aguarda sinal OU intervalo (500 ms; 0 ms em modo drenagem)
    tx: SELECT * FROM outbox_messages
        WHERE published_at IS NULL AND next_attempt_at <= now()
        ORDER BY created_at LIMIT 100 FOR UPDATE SKIP LOCKED
    para cada linha:
        try   PublishAsync(msg)                            -- confirm e timeout inclusos
              published_at = now()
        catch PublishException(IsReturn=true):             -- não roteável: topologia quebrada
              attempts++, last_error, next_attempt_at = now() + backoff(attempts); métrica unroutable; continua
        catch PublishException(IsReturn=false)             -- nack: fila cheia (reject-publish) ou falha interna do broker
           ou OperationCanceled por timeout                -- conexão bloqueada ou broker lento
           ou AlreadyClosedException:                      -- conexão caída ou em recuperação
              attempts++, last_error, next_attempt_at = now() + backoff(attempts)
              publisher.EnterBackpressurePause(); break    -- não adianta tentar as demais neste tick
    commit
    modo drenagem = (lote veio cheio e sem falha de infra)
```

- `FOR UPDATE SKIP LOCKED`: N réplicas da API rodam o publisher sem duplicar trabalho no mesmo tick. Duplicação entre ticks (queda após publicar e antes de commitar `published_at`) é absorvida pelo consumidor.
- Sem máximo de tentativas para falha de infra: o evento tem que sair. `outbox_oldest_pending_age_seconds` é o alarme.
- Limpeza: job diário apaga `published_at < now() - 7 days`.

### 8.4 Alternativas consideradas

Mantidas da v1.0: publicar após o commit (janela de perda), CDC/Debezium (desproporcional), `LISTEN/NOTIFY` (evolução), Outbox do MassTransit (ADR-0005).

### 8.5 Backpressure ponta a ponta (revisão solicitada)

Cadeia de buffers, do cliente ao banco de consolidação, e o que acontece quando cada um enche:

```
Cliente HTTP ──> Management API ──> outbox_messages ──> [publisher] ──> fila quorum (máx 1M) ──> [prefetch 16 × réplicas] ──> PostgreSQL consolidação
                 sempre 201          buffer 1, sem teto     pausa adaptativa   reject-publish       pausa do consumidor
```

| Ponto de pressão | Sinal | Reação | Resultado para o lojista |
|---|---|---|---|
| **Fila cheia** (1M, `reject-publish`) | `basic.nack` → `PublishException(IsReturn=false)` | Publisher entra em `PausaPorBackpressure`: 1 s → 2 s → ... → 30 s, com jitter. Interrompe o lote. Linhas ficam pendentes. | API continua aceitando. Outbox cresce. |
| **Conexão bloqueada** (alarme de memória/disco do broker) | `ConnectionBlockedAsync` ou timeout de 10 s no publish | Flag `blocked` impede novas tentativas até `Unblocked`; se o evento não chegar, o timeout cumpre o mesmo papel. | Idem. |
| **Broker fora** | `AlreadyClosedException` | Pausa do publisher; `RabbitMqConnection` recupera em paralelo. | Idem. |
| **Topologia quebrada** (`basic.return`) | `PublishException(IsReturn=true)` | Backoff **por mensagem**, sem pausar o publisher: outras mensagens com routing key válido continuam saindo. Métrica `unroutable` dispara alerta. | Idem; falha isolada ao evento afetado. |
| **Outbox crescendo** | `outbox_pending_count`, `outbox_oldest_pending_age_seconds` | Health `Degraded` > 60 s, `Unhealthy` > 5 min. **Nenhum teto**: a API nunca rejeita lançamentos por causa da Outbox. É o requisito não funcional nº 1. O limite é o disco do PostgreSQL de gestão, monitorado. | Continua operando. É o comportamento desejado. |
| **Consumidor lento ou pausado** | Profundidade da fila cresce | Nada a fazer no publisher: a fila é exatamente para isso. Escalar réplicas do Worker é a resposta operacional. | Saldo consolidado atrasa; `GET /balances` informa `consolidatedAt` para expor a consistência eventual. |
| **Banco de consolidação lento** | Timeouts transientes nos handlers | Retry em processo; se persistir, pausa do consumidor; fila absorve. | Idem. |
| **Retomada após pausa longa** | Fila com milhares de mensagens | Prefetch limita o em voo a 16 × réplicas; publisher em modo drenagem sem intervalo. Ritmo ditado pelo banco de consolidação. | Drenagem previsível, medida no cenário de carga "Worker parado 60 s". |

Decisão explícita: **não** há limitação de taxa (rate limiting) na Management API por pressão de mensageria. O enunciado exige que a gestão continue operante quando a consolidação falhar; limitar escrita por causa da fila inverteria a prioridade.

---

## 9. Idempotência e mensagens duplicadas

### 9.1 Origens

1. Outbox publicou, broker confirmou, processo caiu antes de `published_at`.
2. Consumidor commitou, canal caiu antes do ack.
3. Operador reprocessou a DLQ.
4. Cliente HTTP repetiu `POST /entries` (fora desta proposta; `Idempotency-Key` opcional na API, em outra etapa).

As três primeiras produzem a **mesma mensagem com o mesmo `MessageId`**. A quarta produz dois lançamentos distintos com dois `EventId`, o que é correto do ponto de vista da mensageria.

### 9.2 Mecanismo (D7)

```sql
CREATE TABLE processed_messages (
    message_id   uuid PRIMARY KEY,
    processed_at timestamptz NOT NULL DEFAULT now(),
    consumer     text NOT NULL
);
```

```csharp
await using var tx = await _db.Database.BeginTransactionAsync(ct);
try
{
    _db.ProcessedMessages.Add(new ProcessedMessage(evt.EventId, ConsumerName));
    await _db.SaveChangesAsync(ct);                       // violação de PK aqui = duplicado
    await _balances.ApplyAsync(evt.BusinessDate, evt.Type, evt.Amount, ct);   // UPSERT atômico
    await tx.CommitAsync(ct);
    return ConsolidationResult.Applied;
}
catch (DbUpdateException ex) when (ex.IsUniqueViolation("pk_processed_messages"))
{
    await tx.RollbackAsync(ct);
    _metrics.Duplicate();
    return ConsolidationResult.AlreadyProcessed;         // consumer faz ack
}
```

- **Exatamente-uma-vez no efeito**, at-least-once na entrega.
- **Retenção (D7):** sem limpeza no desafio. 50/s por 30 dias ≈ 130 milhões de linhas, ≈ 6 GB com índice. SDD documenta retenção de 30 dias com particionamento mensal como evolução.
- **Não usar `redelivered`** como critério: diz que o broker reentregou, não que nós processamos.
- **Comutatividade:** soma por dia; ordem irrelevante; retroativos atualizam o dia certo sem cascata. Saldo acumulado calculado na consulta.

---

## 10. Testes de integração para falhas e recuperação

### 10.1 Infra de teste

- **Testcontainers for .NET**: `rabbitmq:4-management` e `postgres:17`, compartilhados por `ICollectionFixture`.
- **Mesmas definições do Compose:** o container de teste monta `deploy/rabbitmq/rabbitmq.conf` e `definitions.json` via `WithResourceMapping`. Garante que testes exercitam as policies reais, não argumentos declarados só em teste. Divergência entre teste e Compose era um risco introduzido por D5; esta é a mitigação.
- Queda do broker **sem mudar porta**: `rabbitmqctl stop_app` / `start_app` via `ExecAsync`. Reiniciar o container trocaria o mapeamento de porta.
- Conexão bloqueada: `rabbitmqctl set_vm_memory_high_watermark 0.000001` bloqueia publishers; restaurar com o valor padrão `0.6`. Novo na v1.1 para o cenário T19.
- Derrubar conexões: `rabbitmqctl close_all_connections "test"`.
- Inspeção via Management HTTP API: profundidade, `effective_policy_definition`, `x-death`.
- `[Trait("Category", "Integration")]`; CI roda em job separado com Docker.
- Asserções com **FluentAssertions 7.2.2** (D6).

### 10.2 Matriz de cenários

| # | Cenário | Como provocar | Asserções |
|---|---|---|---|
| T1 | Caminho feliz | Lançamento via caso de uso; aguarda publisher e consumer | Saldo correto; `published_at` preenchido; 1 linha em `processed_messages`; fila vazia |
| T2 | Entrega duplicada | Mesma mensagem (mesmo `MessageId`) publicada 2× direto no exchange | Saldo contado 1×; `duplicates = 1`; ambas ackadas |
| T3 | Duplicado concorrente | Mesma mensagem 2× com `DispatchConcurrency = 2` em um Worker | Saldo 1×; sem exceção não tratada; DLQ vazia |
| T4 | Falha transitória seguida de sucesso | Handler fake lança `TimeoutException` nas 2 primeiras | 3 tentativas; ack final; DLQ vazia; `retries = 2` |
| T5 | Mensagem poison | Corpo `{"garbage"}` e outro com `Amount = -1` | Ambas na DLQ com `x-first-death-reason = rejected`; fila principal vazia; Worker segue processando |
| T6 | Crash loop → delivery limit **(D1)** | Handler fake fecha o canal a cada entrega (simula crash) | Após **10** redeliveries a mensagem está na DLQ com `x-death.reason = delivery_limit` e `count = 10`; a policy efetiva reporta `delivery-limit: 10` |
| T7 | PostgreSQL de consolidação fora | Para o container; publica 20; religa | Worker `Paused`; health `Unhealthy`; fila acumula 20; drena ao religar; DLQ vazia; saldo correto |
| T8 | Broker fora durante publicação | `stop_app`; 50 lançamentos via API (todos 201); `start_app` | Durante: 50 pendentes, `oldest_pending_age` crescendo, API saudável. Depois: 50 publicados e consolidados |
| T9 | Broker fora durante consumo | Publica 50; `stop_app` no meio; `start_app` | `RecoverySucceededAsync` disparado; consumidor reanexado pela biblioteca sem reiniciar host; 50 consolidados; sem duplicata |
| T10 | Queda do consumidor com mensagens em voo | `close_all_connections` com handler lento (2 s) e prefetch 16 | Reentregas com `redelivered = true`; inbox impede duplicidade; saldo correto |
| T11 | Outbox: queda entre publish e marcação | Publisher fake lança após `BasicPublishAsync` completar | Publicada 2×; consumidor conta 1; `attempts = 2`; `published_at` preenchido |
| T12 | Concorrência de Workers | 2 hosts Worker no processo de teste; 1000 mensagens, 10 dias | Soma por dia correta; `processed_messages = 1000`; DLQ vazia; tempo registrado |
| T13 | Topologia divergente / canal fechado por erro | Declara a fila com argumento extra antes do Worker subir | `ChannelShutdownAsync` com `PRECONDITION_FAILED`; canal recriado com backoff; sem loop quente; health `Unhealthy` com motivo |
| T14 | Desligamento gracioso | Handler lento (3 s); `StopAsync` no meio | Handler conclui; ack enviado; nada reentregue após reinício |
| T15 | Backpressure por fila cheia | Policy de teste com `max-length = 10`; Worker parado; Outbox com 20 | 10 publicadas; 10 pendentes com `last_error` de nack; publisher em pausa com backoff; ao religar o Worker, as 10 restantes saem |
| **T16** | **Pausa com handlers em andamento** (novo) | Dispatch 4, prefetch 16, handler com `Task.Delay(500)`; derruba o Postgres quando 4 estão em voo | Exatamente 1 `Trip()` efetivo; os 4 em voo terminam com ack ou nack-requeue, nunca sem desfecho; as 12 do buffer são nack-requeue sem tocar no banco; `_inFlight = 0` antes do probe; nenhuma mensagem perdida; soma correta após retomada |
| **T17** | **Duas réplicas, infra cai e volta** (novo) | 2 Workers; Postgres fora por 10 s; 200 mensagens | Ambas `Paused`; probes com instantes distintos (jitter); ambas `Consuming` após retorno; 200 processadas; `processed_messages = 200`; DLQ vazia; backoff não zerado na primeira mensagem após retomada (meia-abertura) |
| **T18** | **Uma réplica saudável, outra em crash loop** (novo) | 2 Workers; o segundo com handler que fecha o canal em toda entrega; 100 mensagens | A réplica saudável consolida 100; `x-delivery-count` observado < 10 na quase totalidade; qualquer mensagem que atinja 10 está na DLQ e é contada; nenhuma perdida |
| **T19** | **Conexão bloqueada pelo broker** (novo) | `set_vm_memory_high_watermark 0.000001`; Outbox com 30 pendentes; restaura após 15 s | Publisher recebe `ConnectionBlocked` ou timeout de 10 s; entra em pausa; nenhuma tentativa durante bloqueio após a primeira; após restaurar, 30 publicadas; nenhuma duplicata além da idempotência |
| **T20** | **Soak de ack/nack concorrente no canal** (novo) | Dispatch 4; 5000 mensagens, 1 a cada 10 poison | 4500 acks, 500 nacks para DLQ; nenhuma exceção de canal ou conexão (`CallbackExceptionAsync`, `ChannelShutdownAsync` com código ≠ 200); contagens exatas |
| **T21** | **Policy efetiva aplicada** (novo) | Após subir o container com `definitions.json` | `GET /api/queues/%2F/consolidation.entry-recorded` retorna `effective_policy_definition` com as 6 chaves e valores esperados; DLQ **não** tem policy; teste falha se a policy estiver ausente |

### 10.3 Testes unitários que acompanham

- `FailureClassifier`: tabela exceção → tipo, incluindo `NpgsqlException.IsTransient`, `PostgresException` `40001/40P01/23505`, `JsonException`, `DomainException`, e o caso de **commit ambíguo** (nunca Poison).
- `ConsumerCircuit`: transições, idempotência de `Trip()`, meia-abertura, reset de backoff após 5 sucessos ou 60 s.
- `ChannelGate`: serialização de chamadas concorrentes (fake de `IChannel` que detecta reentrância).
- `InFlightTracker`: drenagem com timeout; descarte de desfecho de canal antigo.
- Backoff: sequência, teto, jitter dentro do intervalo.
- `OutboxMessage.From(evt)`: `Id == EventId`, routing key derivado de `EventNames`, payload estável (snapshot).
- `OutboxPublisherService`: pausa por backpressure vs backoff por mensagem; modo drenagem.
- `AmqpHeaders`: round-trip de strings e `traceparent`.
- Arquitetura (NetArchTest): regras da §1.4.

### 10.4 O que fica para o relatório de carga

- 50 req/s em `GET /balances/{date}` e 50 lançamentos/s em `POST /entries` com k6: p50/p95/p99, erro, lag lançamento→saldo.
- Worker parado 60 s durante a carga, depois religado: tempo de drenagem.
- Matriz de benchmark de D4: réplicas {1, 2} × dispatch {1, 4, 8}.

---

## Decisões finais aprovadas nesta versão

D1 a D7 conforme §0. Itens **novos** introduzidos pela v1.1 que precisam de aprovação explícita:

| # | Item novo | Seção | Motivo |
|---|---|---|---|
| N1 | Projeto `BuildingBlocks.Messaging.RabbitMq` separado de `Contracts` | §1.4 | Impedir que Application referencie RabbitMQ |
| N2 | `definitions.json` inclui vhost, usuário `cashflow` e permissões, além das policies | §1.2 | Importação em nó limpo não cria usuário padrão |
| N3 | Smoke test e health check opcional verificando policy efetiva | §1.2 item 5, §7.3 | Mitigar o risco de fila sem DLX se as definições não forem carregadas |
| N4 | Timeout de 10 s por publicação e tratamento de `ConnectionBlocked` | §3.2 | Broker em alarme bloqueia sem erro |
| N5 | `ChannelGate` (exclusão mútua para ack/nack) e `multiple: false` sempre | §6.2 | Exigência do guia oficial com dispatch > 1 |
| N6 | Pausa adaptativa do publisher distinta do backoff por mensagem | §8.3, §8.5 | Nack de fila cheia e bloqueio não devem gerar tentativas inúteis |
| N7 | Meia-abertura do circuito: backoff só zera após 5 sucessos ou 60 s | §4.3 | Evitar oscilação com banco intermitente |
| N8 | Testcontainers monta as mesmas `rabbitmq.conf` e `definitions.json` do Compose | §10.1 | Testes fiéis às policies reais |
| N9 | Cenários T16 a T21 | §10.2 | Cobrir os pontos de revisão solicitados |

---

## Referências verificadas em 2026-12-10

- RabbitMQ .NET client API: `CreateChannelOptions`, `IChannel`, `PublishException`, `ConnectionFactory`, `IConnection` (rabbitmq.github.io/rabbitmq-dotnet-client/api)
- RabbitMQ .NET client guide: Sharing Channels Between Threads; Consumer Callbacks, Concurrency and Operation Ordering; Automatic Recovery (rabbitmq.com/client-libraries/dotnet-api-guide)
- RabbitMQ docs 4.4: Quorum Queues, Dead Letter Exchanges, Consumer Prefetch, Confirms, Policies, Definitions
- NuGet: RabbitMQ.Client 7.3.0; FluentAssertions 7.2.2 (Apache-2.0)
