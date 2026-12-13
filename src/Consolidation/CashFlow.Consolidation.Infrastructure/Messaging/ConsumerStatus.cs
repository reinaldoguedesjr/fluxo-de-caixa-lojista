namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Retrato observável do consumidor para o health check e para os testes: estado, motivo da pausa e contadores desde
/// a subida do processo. Atualizado pelo serviço; só leitura para o resto.
/// </summary>
public sealed class ConsumerStatus
{
    private long _applied;
    private long _duplicates;
    private long _poison;
    private long _requeued;
    private long _retries;
    private long _pauses;
    private long _channelFailures;

    public ConsumerState State { get; private set; } = ConsumerState.Connecting;

    public string? PauseReason { get; private set; }

    public DateTimeOffset? PausedSince { get; private set; }

    public string? LastError { get; private set; }

    /// <summary>Entregas aplicadas ao saldo.</summary>
    public long Applied => Interlocked.Read(ref _applied);

    /// <summary>Entregas que a inbox reconheceu como repetidas.</summary>
    public long Duplicates => Interlocked.Read(ref _duplicates);

    /// <summary>Entregas enviadas à DLQ.</summary>
    public long Poison => Interlocked.Read(ref _poison);

    /// <summary>Entregas devolvidas à fila por infraestrutura indisponível ou pausa em curso.</summary>
    public long Requeued => Interlocked.Read(ref _requeued);

    public long Retries => Interlocked.Read(ref _retries);

    /// <summary>Quantas vezes o circuito foi efetivamente disparado.</summary>
    public long Pauses => Interlocked.Read(ref _pauses);

    /// <summary>Acks ou nacks que falharam porque o canal já havia fechado; o broker reentrega essas mensagens.</summary>
    public long ChannelFailures => Interlocked.Read(ref _channelFailures);

    public void SetState(ConsumerState state, string? pauseReason, DateTimeOffset now)
    {
        State = state;
        if (state == ConsumerState.Pausing)
        {
            PauseReason = pauseReason;
            PausedSince = now;
            Interlocked.Increment(ref _pauses);
        }
        else if (state is ConsumerState.Consuming or ConsumerState.Stopped)
        {
            PauseReason = null;
            PausedSince = null;
        }
    }

    public void RecordError(string error) => LastError = error;

    public void RecordApplied() => Interlocked.Increment(ref _applied);

    public void RecordDuplicate() => Interlocked.Increment(ref _duplicates);

    public void RecordPoison() => Interlocked.Increment(ref _poison);

    public void RecordRequeued() => Interlocked.Increment(ref _requeued);

    public void RecordRetry() => Interlocked.Increment(ref _retries);

    public void RecordChannelFailure() => Interlocked.Increment(ref _channelFailures);
}
