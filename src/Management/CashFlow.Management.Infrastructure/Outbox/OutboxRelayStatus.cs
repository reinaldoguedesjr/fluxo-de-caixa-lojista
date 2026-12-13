namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Estado observável do relay para health check e testes. Escrito por uma thread, lido por várias.</summary>
public sealed class OutboxRelayStatus
{
    private volatile string? _pauseReason;
    private long _pausedUntilTicks;
    private long _lastCycleTicks;
    private long _totalPublished;

    public bool IsPaused => _pauseReason is not null;

    public string? PauseReason => _pauseReason;

    public DateTimeOffset? PausedUntil => IsPaused ? new DateTimeOffset(Interlocked.Read(ref _pausedUntilTicks), TimeSpan.Zero) : null;

    public DateTimeOffset? LastCycleAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastCycleTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public long TotalPublished => Interlocked.Read(ref _totalPublished);

    public void RecordCycle(OutboxRelayCycle cycle, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cycle);
        Interlocked.Exchange(ref _lastCycleTicks, now.UtcTicks);
        Interlocked.Add(ref _totalPublished, cycle.Published);
    }

    public void EnterPause(string reason, DateTimeOffset until)
    {
        Interlocked.Exchange(ref _pausedUntilTicks, until.UtcTicks);
        _pauseReason = reason;
    }

    public void LeavePause() => _pauseReason = null;
}
