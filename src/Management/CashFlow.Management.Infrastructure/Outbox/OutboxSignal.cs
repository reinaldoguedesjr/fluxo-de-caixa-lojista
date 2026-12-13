namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Acorda o relay deste processo logo após um commit, para que a publicação não espere o próximo tick de polling.
/// Sinais são coalescidos: dez commits seguidos geram uma só passada do relay, que de todo modo lê em lote.
/// </summary>
public sealed class OutboxSignal : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(0, 1);

    public void Notify()
    {
        if (_semaphore.CurrentCount > 0)
        {
            return;
        }

        try
        {
            _semaphore.Release();
        }
        catch (SemaphoreFullException)
        {
            // Outro commit sinalizou entre a verificação e o Release: o sinal já está pendente.
        }
    }

    /// <summary>Espera um sinal ou o fim do intervalo; devolve verdadeiro se houve sinal.</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _semaphore.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _semaphore.Dispose();
}
