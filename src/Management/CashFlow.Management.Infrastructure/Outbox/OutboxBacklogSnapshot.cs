namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Última leitura conhecida do backlog da Outbox, compartilhada entre quem a mede (amostrador e health check) e quem a
/// expõe (gauges do OpenTelemetry, que precisam de uma leitura síncrona). Escrita por uma thread, lida por várias.
/// </summary>
public sealed class OutboxBacklogSnapshot
{
    private volatile OutboxBacklog _current = OutboxBacklog.Empty;
    private long _sampledAtTicks;

    public OutboxBacklog Current => _current;

    public DateTimeOffset? SampledAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _sampledAtTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public void Update(OutboxBacklog backlog, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(backlog);
        _current = backlog;
        Interlocked.Exchange(ref _sampledAtTicks, now.UtcTicks);
    }
}
