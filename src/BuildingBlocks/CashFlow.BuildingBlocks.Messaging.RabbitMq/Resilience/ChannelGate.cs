namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;

/// <summary>
/// Exclusão mútua sobre um <c>IChannel</c>. O guia do cliente .NET exige que publicações, acks e nacks em um canal
/// compartilhado nunca se sobreponham (§3.3 e §6.2 da proposta): frames entrelaçados fecham a conexão inteira.
/// </summary>
public sealed class ChannelGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>Verdadeiro enquanto alguma operação detém o canal; útil em testes.</summary>
    public bool IsHeld => _semaphore.CurrentCount == 0;

    public async Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            await operation(cancellationToken);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            return await operation(cancellationToken);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public void Dispose() => _semaphore.Dispose();
}
