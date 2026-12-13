using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace CashFlow.Management.Infrastructure.Messaging;

/// <summary>
/// Publica mensagens da Outbox com publisher confirms rastreados e <c>mandatory</c> (proposta §3): o método só retorna
/// quando o broker aceitou a mensagem em fila. Um canal por publisher, protegido por <see cref="ChannelGate"/>, e
/// timeout por publicação porque um broker em alarme bloqueia sem erro (§3.2). O canal é recriado sob demanda. Cada
/// publicação abre um span filho do trace da requisição de origem e propaga o <c>traceparent</c> no cabeçalho AMQP (ADR-0013).
/// </summary>
public sealed class RabbitMqEventPublisher(
    RabbitMqConnection connection,
    IOptions<RabbitMqOptions> options,
    MessagingMetrics metrics,
    ILogger<RabbitMqEventPublisher> logger,
    TimeProvider timeProvider) : IOutboxPublisher, IAsyncDisposable
{
    private readonly ChannelGate _gate = new();
    private IChannel? _channel;

    public bool IsBlocked => connection.IsBlocked;

    public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (connection.IsBlocked)
        {
            throw new OutboxPublishException(PublishFailureKind.Blocked, $"Conexão bloqueada pelo broker: {connection.BlockedReason}.");
        }

        var publishTimeout = options.Value.PublishTimeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(publishTimeout);

        using var activity = StartPublishActivity(message);
        try
        {
            await _gate.RunAsync(async token =>
            {
                var channel = await GetOrCreateChannelAsync(token);
                var started = timeProvider.GetTimestamp();
                await channel.BasicPublishAsync(
                    CashFlowTopology.EventsExchange,
                    message.MessageType,
                    mandatory: true,
                    BuildProperties(message, activity?.Id ?? message.TraceParent),
                    Encoding.UTF8.GetBytes(message.Payload),
                    token);
                metrics.ConfirmLatency(timeProvider.GetElapsedTime(started).TotalMilliseconds);
            }, timeout.Token);

            metrics.Published();
        }
        catch (PublishException exception) when (exception.IsReturn)
        {
            metrics.PublishFailed("unroutable");
            activity?.SetStatus(ActivityStatusCode.Error, "unroutable");
            throw new OutboxPublishException(PublishFailureKind.Unroutable, $"Nenhuma fila ligada à routing key '{message.MessageType}'.", exception);
        }
        catch (PublishException exception)
        {
            metrics.PublishFailed("rejected");
            activity?.SetStatus(ActivityStatusCode.Error, "rejected");
            throw new OutboxPublishException(PublishFailureKind.Rejected, "O broker recusou a mensagem (nack): fila cheia ou falha interna.", exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            metrics.PublishFailed("timeout");
            activity?.SetStatus(ActivityStatusCode.Error, "timeout");
            if (connection.IsBlocked)
            {
                // Bloqueio confirmado pelo broker: a conexão fica viva para receber o connection.unblocked, e o relay
                // não tenta mais nada até lá. A publicação pendente pode ser entregue após o desbloqueio; a repetição
                // dela pelo relay vira um duplicado que a inbox do consumidor absorve.
                throw new OutboxPublishException(
                    PublishFailureKind.Blocked,
                    string.Create(CultureInfo.InvariantCulture, $"Conexão bloqueada pelo broker ({connection.BlockedReason}); sem confirm em {publishTimeout.TotalSeconds:F0} s."),
                    exception);
            }

            // Sem confirm e sem aviso de bloqueio: o broker não responde. Descarta tudo sem esperar o par.
            _channel = null;
            await connection.ResetAsync(string.Create(CultureInfo.InvariantCulture, $"sem confirm do broker em {publishTimeout.TotalSeconds:F0} s"));
            throw new OutboxPublishException(
                PublishFailureKind.Blocked,
                string.Create(CultureInfo.InvariantCulture, $"O broker não confirmou a publicação em {publishTimeout.TotalSeconds:F0} s."),
                exception);
        }
        catch (Exception exception) when (IsUnavailable(exception))
        {
            metrics.PublishFailed("unavailable");
            activity?.SetStatus(ActivityStatusCode.Error, "unavailable");
            _channel = null;
            throw new OutboxPublishException(PublishFailureKind.Unavailable, "Broker indisponível ou conexão perdida.", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        var channel = _channel;
        _channel = null;
        if (channel is not null)
        {
            await DiscardAsync(channel);
        }

        _gate.Dispose();
    }

    private static bool IsUnavailable(Exception exception) =>
        exception is BrokerUnavailableException
            or BrokerUnreachableException
            or AlreadyClosedException
            or OperationInterruptedException
            or ChannelAllocationException
            or SocketException
            or IOException
            or TimeoutException
            or ObjectDisposedException;

    private async Task<IChannel> GetOrCreateChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true } open)
        {
            return open;
        }

        if (_channel is not null)
        {
            await DiscardAsync(_channel);
            _channel = null;
        }

        var current = await connection.GetAsync(cancellationToken);
        var channel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        channel.BasicReturnAsync += OnBasicReturnAsync;
        channel.ChannelShutdownAsync += OnChannelShutdownAsync;

        await CashFlowTopology.DeclareAsync(channel, cancellationToken);
        _channel = channel;
        return channel;
    }

    private Task OnBasicReturnAsync(object sender, BasicReturnEventArgs args)
    {
        MessagingLog.MessageReturned(logger, args.BasicProperties.MessageId, args.RoutingKey, args.ReplyCode, args.ReplyText);
        return Task.CompletedTask;
    }

    private Task OnChannelShutdownAsync(object sender, ShutdownEventArgs args)
    {
        if (args.ReplyCode != Constants.ReplySuccess)
        {
            MessagingLog.ChannelClosedByBroker(logger, args.ReplyCode, args.ReplyText);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Span de produção, filho do trace da requisição que gravou o lançamento quando ela trazia um; o relay roda fora
    /// de qualquer requisição, então sem o <c>traceparent</c> guardado o span seria uma raiz solta.
    /// </summary>
    private static Activity? StartPublishActivity(OutboxMessage message)
    {
        var activity = MessagingActivitySource.Instance.StartActivity(
            $"{CashFlowTopology.EventsExchange} publish",
            ActivityKind.Producer,
            parentId: message.TraceParent);
        if (activity is null)
        {
            return null;
        }

        activity.SetTag("messaging.system", "rabbitmq");
        activity.SetTag("messaging.operation.type", "publish");
        activity.SetTag("messaging.destination.name", CashFlowTopology.EventsExchange);
        activity.SetTag("messaging.rabbitmq.destination.routing_key", message.MessageType);
        activity.SetTag("messaging.message.id", message.MessageId.ToString());
        activity.SetTag("messaging.message.conversation_id", message.CorrelationId);
        activity.SetTag("cashflow.outbox.attempt", message.Attempts);
        return activity;
    }

    private BasicProperties BuildProperties(OutboxMessage message, string? traceParent)
    {
        var properties = new BasicProperties
        {
            MessageId = message.MessageId.ToString(),
            Type = message.MessageType,
            ContentType = "application/json",
            ContentEncoding = "utf-8",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
            AppId = options.Value.ClientProvidedName,
        };

        if (message.CorrelationId is not null)
        {
            properties.CorrelationId = message.CorrelationId;
        }

        AmqpHeaders.SetTraceParent(properties, traceParent);
        return properties;
    }

    private static async Task DiscardAsync(IChannel channel)
    {
        try
        {
            await channel.DisposeAsync();
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or ObjectDisposedException or TimeoutException)
        {
            // Canal já morto junto com a conexão.
        }
    }
}
