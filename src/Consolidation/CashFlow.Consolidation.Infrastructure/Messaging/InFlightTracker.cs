namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Conta os handlers em andamento para que a pausa e o desligamento esperem cada entrega chegar a um desfecho
/// (ack ou nack) antes de seguir (proposta §4.3, passo 5, e §7.4).
/// </summary>
public sealed class InFlightTracker
{
    private readonly Lock _lock = new();
    private int _count;
    private TaskCompletionSource _drained = CreateCompleted();

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    public IDisposable Track()
    {
        lock (_lock)
        {
            if (_count == 0)
            {
                _drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _count++;
        }

        return new Lease(this);
    }

    /// <summary>Espera o contador chegar a zero. Devolve falso se o prazo acabou antes.</summary>
    public async Task<bool> WaitUntilDrainedAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task drained;
        lock (_lock)
        {
            drained = _drained.Task;
        }

        if (drained.IsCompleted)
        {
            return true;
        }

        var completed = await Task.WhenAny(drained, Task.Delay(timeout, cancellationToken));
        return completed == drained;
    }

    private void Release()
    {
        lock (_lock)
        {
            _count--;
            if (_count == 0)
            {
                _drained.TrySetResult();
            }
        }
    }

    private static TaskCompletionSource CreateCompleted()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }

    private sealed class Lease(InFlightTracker tracker) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                tracker.Release();
            }
        }
    }
}
