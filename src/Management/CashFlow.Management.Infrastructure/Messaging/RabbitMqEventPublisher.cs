using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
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
/// quando o broker aceitou a mensagem em fila. Um pool de <see cref="RabbitMqOptions.PublisherChannels"/> canais, cada
/// um usado por uma publicação de cada vez (ADR-0014): publicações concorrentes nunca partilham um canal, como exige o
/// guia do cliente .NET. Timeout por publicação porque um broker em alarme bloqueia sem erro (§3.2); canais recriados
/// sob demanda. Cada publicação abre um span filho do trace da requisição de origem e propaga o <c>traceparent</c>
/// no cabeçalho AMQP (ADR-0013).
/// </summary>
public sealed class RabbitMqEventPublisher(
    RabbitMqConnection connection,
    IOptions<RabbitMqOptions> options,
    MessagingMetrics metrics,
    ILogger<RabbitMqEventPublisher> logger,
    TimeProvider timeProvider) : IOutboxPublisher, IAsyncDisposable
{
    private readonly Channel<PublisherChannelSlot> _slots = CreateSlots(options.Value.PublisherChannels);

    public bool IsBlocked => connection.IsBlocked;

    public int MaxConcurrentPublishes => options.Value.PublisherChannels;

    public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (connection.IsBlocked)
        {
            throw new OutboxPublishException(PublishFailureKind.Blocked, $"Conexão bloqueada pelo broker: {connection.BlockedReason}.");
        }

        // A espera por uma vaga usa o token de fora: todas as vagas ocupadas não é silêncio do broker, e não pode
        // virar timeout de publicação.
        var slot = await _slots.Reader.ReadAsync(cancellationToken);
        try
        {
            await PublishOnSlotAsync(slot, message, cancellationToken);
        }
        finally
        {
            _slots.Writer.TryWrite(slot);
        }
    }

    private async Task PublishOnSlotAsync(PublisherChannelSlot slot, OutboxMessage message, CancellationToken cancellationToken)
    {
        var publishTimeout = options.Value.PublishTimeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(publishTimeout);

        using var activity = StartPublishActivity(message);
        try
        {
            var channel = await GetOrCreateChannelAsync(slot, timeout.Token);
            var started = timeProvider.GetTimestamp();
            await channel.BasicPublishAsync(
                CashFlowTopology.EventsExchange,
                message.MessageType,
                mandatory: true,
                BuildProperties(message, activity?.Id ?? message.TraceParent),
                Encoding.UTF8.GetBytes(message.Payload),
                timeout.Token);
            metrics.ConfirmLatency(timeProvider.GetElapsedTime(started).TotalMilliseconds);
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

            // Sem confirm e sem aviso de bloqueio: o broker não responde. Descarta tudo sem esperar o par; os canais das
            // outras vagas morrem com a conexão e são recriados no próximo uso.
            slot.Channel = null;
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
            slot.Channel = null;
            throw new OutboxPublishException(PublishFailureKind.Unavailable, "Broker indisponível ou conexão perdida.", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _slots.Writer.TryComplete();
        while (_slots.Reader.TryRead(out var slot))
        {
            var channel = slot.Channel;
            slot.Channel = null;
            if (channel is not null)
            {
                await DiscardAsync(channel);
            }
        }
    }

    private static Channel<PublisherChannelSlot> CreateSlots(int count)
    {
        var slots = Channel.CreateBounded<PublisherChannelSlot>(new BoundedChannelOptions(Math.Max(1, count)) { SingleReader = false, SingleWriter = false });
        for (var i = 0; i < Math.Max(1, count); i++)
        {
            slots.Writer.TryWrite(new PublisherChannelSlot());
        }

        return slots;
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

    private async Task<IChannel> GetOrCreateChannelAsync(PublisherChannelSlot slot, CancellationToken cancellationToken)
    {
        if (slot.Channel is { IsOpen: true } open)
        {
            return open;
        }

        if (slot.Channel is not null)
        {
            await DiscardAsync(slot.Channel);
            slot.Channel = null;
        }

        var current = await connection.GetAsync(cancellationToken);
        var channel = await current.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        channel.BasicReturnAsync += OnBasicReturnAsync;
        channel.ChannelShutdownAsync += OnChannelShutdownAsync;

        await CashFlowTopology.DeclareAsync(channel, cancellationToken);
        slot.Channel = channel;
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
