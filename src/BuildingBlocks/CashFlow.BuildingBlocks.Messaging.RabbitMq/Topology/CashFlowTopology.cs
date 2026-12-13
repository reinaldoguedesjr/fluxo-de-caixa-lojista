using RabbitMQ.Client;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;

/// <summary>
/// Nomes e declaração da topologia (proposta §1.2, decisão D5). O código declara a estrutura: exchanges, filas com o
/// único argumento <c>x-queue-type=quorum</c> e bindings. Parâmetros operacionais (DLX, delivery limit, overflow,
/// max-length, estratégia de dead-letter) ficam na policy de <c>deploy/rabbitmq/definitions.json</c>. A declaração é
/// idempotente e é chamada por publisher e consumer, de modo que a ordem de subida dos processos não importa.
/// </summary>
public static class CashFlowTopology
{
    public const string EventsExchange = "cashflow.events";

    public const string DeadLetterExchange = "cashflow.dlx";

    public const string EntryRecordedQueue = "consolidation.entry-recorded";

    public const string EntryRecordedDeadLetterQueue = "consolidation.entry-recorded.dlq";

    public const string EntryRecordedRoutingKey = "entry.recorded.v1";

    public static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);

        await channel.ExchangeDeclareAsync(EventsExchange, ExchangeType.Topic, durable: true, autoDelete: false, arguments: null, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Direct, durable: true, autoDelete: false, arguments: null, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(EntryRecordedQueue, durable: true, exclusive: false, autoDelete: false, arguments: QuorumQueueArguments(), cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(EntryRecordedDeadLetterQueue, durable: true, exclusive: false, autoDelete: false, arguments: QuorumQueueArguments(), cancellationToken: cancellationToken);

        await channel.QueueBindAsync(EntryRecordedQueue, EventsExchange, EntryRecordedRoutingKey, arguments: null, cancellationToken: cancellationToken);
        await channel.QueueBindAsync(EntryRecordedDeadLetterQueue, DeadLetterExchange, EntryRecordedDeadLetterQueue, arguments: null, cancellationToken: cancellationToken);
    }

    // O tipo da fila só pode ser fixado na declaração; policies não o alteram. Por isso é o único argumento no código.
    private static Dictionary<string, object?> QuorumQueueArguments() => new() { ["x-queue-type"] = "quorum" };
}
