using System.Diagnostics.Metrics;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;

/// <summary>
/// Métricas de mensageria no padrão <c>System.Diagnostics.Metrics</c>. A exportação (OpenTelemetry) é configurada
/// pelo host; aqui só se registra o que aconteceu.
/// </summary>
public sealed class MessagingMetrics : IDisposable
{
    public const string MeterName = "CashFlow.Messaging";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _published;
    private readonly Counter<long> _publishFailures;
    private readonly Counter<long> _publisherPauses;
    private readonly Counter<long> _connections;
    private readonly Counter<long> _disconnections;
    private readonly Counter<long> _connectionBlocks;
    private readonly Histogram<double> _confirmLatency;
    private readonly Counter<long> _consumed;
    private readonly Counter<long> _handlerRetries;
    private readonly Counter<long> _consumerPauses;
    private readonly Counter<long> _deadLettered;
    private readonly Histogram<double> _handleLatency;

    public MessagingMetrics()
    {
        _consumed = _meter.CreateCounter<long>("cashflow.messaging.consumed", "{message}", "Entregas com desfecho, por desfecho: applied, duplicate, poison, requeued.");
        _handlerRetries = _meter.CreateCounter<long>("cashflow.messaging.handler_retries", "{retry}", "Novas tentativas em processo após falha transitória.");
        _consumerPauses = _meter.CreateCounter<long>("cashflow.messaging.consumer_pauses", "{pause}", "Pausas do consumidor por infraestrutura indisponível.");
        _deadLettered = _meter.CreateCounter<long>("cashflow.messaging.dead_lettered", "{message}", "Mensagens enviadas à DLQ pelo consumidor, por motivo.");
        _handleLatency = _meter.CreateHistogram<double>("cashflow.messaging.handle_latency", "ms", "Tempo do recebimento ao ack ou nack.");
        _published = _meter.CreateCounter<long>("cashflow.messaging.published", "{message}", "Mensagens confirmadas pelo broker.");
        _publishFailures = _meter.CreateCounter<long>("cashflow.messaging.publish_failures", "{message}", "Publicações que falharam, por motivo.");
        _publisherPauses = _meter.CreateCounter<long>("cashflow.messaging.publisher_pauses", "{pause}", "Pausas do relay por backpressure ou indisponibilidade.");
        _connections = _meter.CreateCounter<long>("cashflow.messaging.connections", "{connection}", "Conexões abertas com o broker.");
        _disconnections = _meter.CreateCounter<long>("cashflow.messaging.disconnections", "{connection}", "Conexões encerradas ou perdidas.");
        _connectionBlocks = _meter.CreateCounter<long>("cashflow.messaging.connection_blocks", "{event}", "Vezes em que o broker bloqueou a conexão.");
        _confirmLatency = _meter.CreateHistogram<double>("cashflow.messaging.confirm_latency", "ms", "Tempo entre o envio e o confirm do broker.");
    }

    public void Published() => _published.Add(1);

    public void PublishFailed(string reason) => _publishFailures.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void PublisherPaused(string reason) => _publisherPauses.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void Connected() => _connections.Add(1);

    public void Disconnected() => _disconnections.Add(1);

    public void ConnectionBlocked() => _connectionBlocks.Add(1);

    public void ConfirmLatency(double milliseconds) => _confirmLatency.Record(milliseconds);

    public void Consumed(string outcome) => _consumed.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void HandlerRetried() => _handlerRetries.Add(1);

    public void ConsumerPaused(string reason) => _consumerPauses.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void DeadLettered(string reason) => _deadLettered.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void HandleLatency(double milliseconds) => _handleLatency.Record(milliseconds);

    public void Dispose() => _meter.Dispose();
}
