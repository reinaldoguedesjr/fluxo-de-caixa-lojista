using System.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Application.Contracts;
using CashFlow.Consolidation.Infrastructure.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Consumidor de <c>consolidation.entry-recorded</c> (proposta de mensageria §2.2, §4 e §6). Um canal exclusivo para
/// consumo, handlers em paralelo (dispatch) com ack e nack serializados pelo <see cref="ChannelGate"/> e sempre
/// <c>multiple: false</c>; exatamente um desfecho por entrega. Falha de infraestrutura devolve a mensagem à fila e
/// pausa o consumo até o probe passar; mensagem inválida vai à DLQ. Como a recuperação automática do cliente está
/// desligada (D9), canal ou conexão perdidos levam ao mesmo caminho de reabertura com backoff.
/// </summary>
public sealed class EntryRecordedConsumer : BackgroundService
{
    private readonly RabbitMqConnection _connection;
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly ConsumerOptions _options;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IInfrastructureProbe _probe;
    private readonly ConsumerStatus _status;
    private readonly MessagingMetrics _metrics;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EntryRecordedConsumer> _logger;
    private readonly ConsumerCircuit _circuit;
    private readonly ChannelGate _ackGate = new();
    private readonly InFlightTracker _inFlight = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _handlerCts = new();

    private IChannel? _channel;
    private AsyncEventingBasicConsumer? _consumer;
    private string? _consumerTag;
    private volatile bool _channelLost;

    public EntryRecordedConsumer(
        RabbitMqConnection connection,
        IOptions<RabbitMqOptions> rabbitOptions,
        IOptions<ConsumerOptions> options,
        IServiceScopeFactory scopeFactory,
        IInfrastructureProbe probe,
        ConsumerStatus status,
        MessagingMetrics metrics,
        ConsolidationMetrics consolidationMetrics,
        TimeProvider timeProvider,
        ILogger<EntryRecordedConsumer> logger)
    {
        ArgumentNullException.ThrowIfNull(rabbitOptions);
        ArgumentNullException.ThrowIfNull(options);
        // Recebido só para existir desde a subida: os gauges do consumidor nascem com ele.
        ArgumentNullException.ThrowIfNull(consolidationMetrics);

        _connection = connection;
        _rabbitOptions = rabbitOptions.Value;
        _options = options.Value;
        _scopeFactory = scopeFactory;
        _probe = probe;
        _status = status;
        _metrics = metrics;
        _timeProvider = timeProvider;
        _logger = logger;
        _circuit = new ConsumerCircuit(_options);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var reconnect = new Backoff(_rabbitOptions.ReconnectInitialDelay, _rabbitOptions.ReconnectMaxDelay);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (_channel is not { IsOpen: true } || _channelLost)
                {
                    try
                    {
                        await OpenAsync(stoppingToken);
                        reconnect.Reset();
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        var delay = reconnect.Next();
                        _circuit.MarkConnecting();
                        SetState(ConsumerState.Connecting);
                        ConsumerLog.ConnectFailed(_logger, exception, exception.Message, delay.TotalSeconds);
                        await Task.Delay(delay, _timeProvider, stoppingToken);
                        continue;
                    }
                }

                // Dorme até um handler disparar o circuito ou o canal cair.
                await _wake.WaitAsync(stoppingToken);

                if (_circuit.State == ConsumerState.Pausing)
                {
                    await PauseAndRecoverAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Desligamento do host.
        }
        finally
        {
            _circuit.MarkStopped();
            SetState(ConsumerState.Stopped);
            ConsumerLog.Stopped(_logger, _status.Applied, _status.Duplicates, _status.Poison, _status.Requeued);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Ordem do desligamento gracioso (§7.4): o broker para de entregar, os handlers em voo terminam e confirmam,
        // só então o laço é cancelado. O que não foi confirmado volta à fila.
        ConsumerLog.Stopping(_logger, _options.ShutdownDrainTimeout.TotalSeconds, _inFlight.Count);
        await CancelConsumerAsync(cancellationToken);
        await _inFlight.WaitUntilDrainedAsync(_options.ShutdownDrainTimeout, cancellationToken);
        await _handlerCts.CancelAsync();
        await base.StopAsync(cancellationToken);
        await DiscardChannelAsync();
    }

    public override void Dispose()
    {
        _ackGate.Dispose();
        _wake.Dispose();
        _handlerCts.Dispose();
        base.Dispose();
    }

    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        await DiscardChannelAsync();

        var connection = await _connection.GetAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: false,
                publisherConfirmationTrackingEnabled: false,
                consumerDispatchConcurrency: _options.DispatchConcurrency),
            cancellationToken);
        channel.ChannelShutdownAsync += OnChannelShutdownAsync;

        await CashFlowTopology.DeclareAsync(channel, cancellationToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _options.Prefetch, global: false, cancellationToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += OnReceivedAsync;

        _channelLost = false;
        _channel = channel;
        _consumer = consumer;
        _consumerTag = await channel.BasicConsumeAsync(CashFlowTopology.EntryRecordedQueue, autoAck: false, consumer, cancellationToken);

        _circuit.MarkConsuming(_timeProvider.GetUtcNow());
        SetState(ConsumerState.Consuming);
        ConsumerLog.Consuming(_logger, CashFlowTopology.EntryRecordedQueue, _options.Prefetch, _options.DispatchConcurrency, _consumerTag);
    }

    private async Task PauseAndRecoverAsync(CancellationToken cancellationToken)
    {
        var pausedAt = _timeProvider.GetUtcNow();
        var reason = _circuit.PauseReason ?? "motivo não informado";

        // basic.cancel não fecha o canal: acks e nacks dos handlers em voo continuam válidos.
        await CancelConsumerAsync(cancellationToken);
        var drained = await _inFlight.WaitUntilDrainedAsync(_options.ShutdownDrainTimeout, cancellationToken);

        var delay = _circuit.MarkPaused();
        SetState(ConsumerState.Paused);
        _metrics.ConsumerPaused(reason);
        ConsumerLog.Paused(_logger, reason, drained, delay.TotalSeconds);

        while (true)
        {
            await Task.Delay(delay, _timeProvider, cancellationToken);
            if (await _probe.IsHealthyAsync(cancellationToken))
            {
                break;
            }

            delay = _circuit.ProbeFailed();
            ConsumerLog.ProbeFailed(_logger, _circuit.Failures, delay.TotalSeconds);
        }

        _circuit.MarkResuming();
        SetState(ConsumerState.Resuming);
        try
        {
            await ResumeAsync(cancellationToken);
            var pausedSeconds = (_timeProvider.GetUtcNow() - pausedAt).TotalSeconds;
            ConsumerLog.Resumed(_logger, pausedSeconds, _circuit.Failures);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // O banco voltou, mas o broker não respondeu: volta ao laço principal, que reabre com backoff.
            _channelLost = true;
            _circuit.MarkConnecting();
            SetState(ConsumerState.Connecting);
            ConsumerLog.ConnectFailed(_logger, exception, exception.Message, 0);
            Signal();
        }
    }

    private async Task ResumeAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true } channel && !_channelLost && _consumer is { } consumer)
        {
            _consumerTag = await channel.BasicConsumeAsync(CashFlowTopology.EntryRecordedQueue, autoAck: false, consumer, cancellationToken);
            _circuit.MarkConsuming(_timeProvider.GetUtcNow());
            SetState(ConsumerState.Consuming);
            return;
        }

        await OpenAsync(cancellationToken);
    }

    private async Task OnReceivedAsync(object sender, BasicDeliverEventArgs args)
    {
        var channel = ((AsyncEventingBasicConsumer)sender).Channel;
        var cancellationToken = _handlerCts.Token;
        var messageId = args.BasicProperties.MessageId;
        var started = _timeProvider.GetTimestamp();
        using var lease = _inFlight.Track();

        if (_circuit.IsPaused)
        {
            // Entrega que já estava no buffer de prefetch quando o circuito disparou: volta sem tocar o banco (§4.3, passo 4).
            ConsumerLog.RequeuedWhilePaused(_logger, messageId);
            _status.RecordRequeued();
            _metrics.Consumed("requeued");
            await SettleAsync(channel, args.DeliveryTag, DeliveryOutcome.NackRequeue, cancellationToken);
            return;
        }

        // Span de consumo ligado ao trace da requisição que gerou o evento (ADR-0013); os comandos ao banco e as linhas
        // de log do handler ficam debaixo dele.
        using var activity = StartProcessActivity(args);

        DeliveryOutcome outcome;
        string? tripReason = null;
        try
        {
            var integrationEvent = EventSerializer.Deserialize(args.BasicProperties, args.Body);
            var result = await ConsolidateWithRetryAsync(integrationEvent, messageId, cancellationToken);
            var now = _timeProvider.GetUtcNow();
            if (result == ConsolidationOutcome.Applied)
            {
                _status.RecordApplied();
                _metrics.Consumed("applied");
                var deliveryCount = DeliveryCount(args);
                ConsumerLog.Applied(_logger, messageId, integrationEvent.EntryDate, integrationEvent.EntryId, deliveryCount);
            }
            else
            {
                _status.RecordDuplicate();
                _metrics.Consumed("duplicate");
                ConsumerLog.Duplicate(_logger, messageId, args.Redelivered);
            }

            _circuit.RecordSuccess(now);
            outcome = DeliveryOutcome.Ack;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Sem ack nem nack: o broker reenfileira e a inbox absorve a reentrega.
            ConsumerLog.AbandonedOnShutdown(_logger, messageId);
            return;
        }
        catch (Exception exception)
        {
            var kind = FailureClassifier.Classify(exception);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.SetTag("cashflow.failure_kind", kind.ToString());
            if (kind == FailureKind.Poison)
            {
                ConsumerLog.Poison(_logger, exception, messageId, exception.Message);
                _status.RecordPoison();
                _metrics.Consumed("poison");
                _metrics.DeadLettered("poison");
                outcome = DeliveryOutcome.NackToDeadLetter;
            }
            else
            {
                // Transiente esgotado conta como infraestrutura (§4.1): a mensagem não é culpada.
                ConsumerLog.InfrastructureFailure(_logger, exception, messageId, kind);
                _status.RecordRequeued();
                _status.RecordError(exception.Message);
                _metrics.Consumed("requeued");
                outcome = DeliveryOutcome.NackRequeue;
                tripReason = $"{kind}: {exception.GetType().Name}: {exception.Message}";
            }
        }

        activity?.SetTag("messaging.rabbitmq.delivery_outcome", outcome.ToString());

        await SettleAsync(channel, args.DeliveryTag, outcome, cancellationToken);
        _metrics.HandleLatency(_timeProvider.GetElapsedTime(started).TotalMilliseconds);

        if (tripReason is not null && _circuit.Trip(tripReason))
        {
            SetState(ConsumerState.Pausing, tripReason);
            Signal();
        }
    }

    private static Activity? StartProcessActivity(BasicDeliverEventArgs args)
    {
        var properties = args.BasicProperties;
        var activity = MessagingActivitySource.Instance.StartActivity(
            $"{CashFlowTopology.EntryRecordedQueue} process",
            ActivityKind.Consumer,
            parentId: AmqpHeaders.GetTraceParent(properties));
        if (activity is null)
        {
            return null;
        }

        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.operation.type", "process");
        activity.SetTag("messaging.destination.name", CashFlowTopology.EntryRecordedQueue);
        activity.SetTag("messaging.rabbitmq.destination.routing_key", args.RoutingKey);
        activity.SetTag("messaging.message.id", properties.MessageId);
        activity.SetTag("messaging.message.conversation_id", properties.CorrelationId);
        activity.SetTag("messaging.rabbitmq.message.delivery_count", DeliveryCount(args));
        activity.SetTag("messaging.rabbitmq.message.redelivered", args.Redelivered);
        return activity;
    }

    private async Task<ConsolidationOutcome> ConsolidateWithRetryAsync(EntryRecordedV1 integrationEvent, string? messageId, CancellationToken cancellationToken)
    {
        var delays = _options.RetryDelays;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<ConsolidateEntryHandler>();
                return await handler.HandleAsync(integrationEvent, cancellationToken);
            }
            catch (Exception exception) when (attempt < delays.Count && FailureClassifier.Classify(exception) == FailureKind.Transient)
            {
                // Jitter de ±20% para réplicas não baterem no banco em sincronia.
                var delay = delays[attempt] * (0.8 + (Random.Shared.NextDouble() * 0.4));
                ConsumerLog.Retrying(_logger, exception, messageId, attempt + 1, delays.Count, delay.TotalMilliseconds);
                _status.RecordRetry();
                _metrics.HandlerRetried();
                await Task.Delay(delay, _timeProvider, cancellationToken);
            }
        }
    }

    private async Task SettleAsync(IChannel channel, ulong deliveryTag, DeliveryOutcome outcome, CancellationToken cancellationToken)
    {
        if (outcome == DeliveryOutcome.None)
        {
            return;
        }

        // Delivery tag é por canal: em um canal que já fechou, o broker já reenfileirou a entrega (§6.2, item 6).
        if (!ReferenceEquals(channel, _channel) || !channel.IsOpen)
        {
            _status.RecordChannelFailure();
            return;
        }

        try
        {
            await _ackGate.RunAsync(
                token => outcome switch
                {
                    DeliveryOutcome.Ack => channel.BasicAckAsync(deliveryTag, multiple: false, token).AsTask(),
                    DeliveryOutcome.NackToDeadLetter => channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false, token).AsTask(),
                    _ => channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, token).AsTask(),
                },
                cancellationToken);
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or ObjectDisposedException or TimeoutException)
        {
            _status.RecordChannelFailure();
            ConsumerLog.AcknowledgementFailed(_logger, exception, outcome, deliveryTag);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Desligamento forçado: o broker reenfileira.
        }
    }

    private async Task CancelConsumerAsync(CancellationToken cancellationToken)
    {
        var tag = _consumerTag;
        _consumerTag = null;
        if (tag is null || _channel is not { IsOpen: true } channel)
        {
            return;
        }

        try
        {
            await channel.BasicCancelAsync(tag, noWait: false, cancellationToken);
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or ObjectDisposedException or TimeoutException)
        {
            // Canal já fechado: o broker já cancelou o consumidor e reenfileirou o que estava em voo.
        }
    }

    private async Task DiscardChannelAsync()
    {
        var channel = _channel;
        _channel = null;
        _consumer = null;
        _consumerTag = null;
        if (channel is null)
        {
            return;
        }

        channel.ChannelShutdownAsync -= OnChannelShutdownAsync;
        try
        {
            await channel.DisposeAsync();
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or ObjectDisposedException or TimeoutException)
        {
            // Canal já morto junto com a conexão.
        }
    }

    private Task OnChannelShutdownAsync(object sender, ShutdownEventArgs args)
    {
        ConsumerLog.ChannelLost(_logger, args.ReplyCode, args.ReplyText);
        _channelLost = true;
        if (_circuit.State == ConsumerState.Consuming)
        {
            _circuit.MarkConnecting();
            SetState(ConsumerState.Connecting);
        }

        Signal();
        return Task.CompletedTask;
    }

    private void Signal()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Já havia um sinal pendente; um basta.
        }
        catch (ObjectDisposedException)
        {
            // Host já descartado.
        }
    }

    private void SetState(ConsumerState state, string? reason = null) => _status.SetState(state, reason, _timeProvider.GetUtcNow());

    private static long DeliveryCount(BasicDeliverEventArgs args) =>
        args.BasicProperties.Headers is { } headers && headers.TryGetValue("x-delivery-count", out var value) && value is long count
            ? count + 1
            : 1;
}
