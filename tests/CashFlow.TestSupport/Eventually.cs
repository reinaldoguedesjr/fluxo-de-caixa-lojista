namespace CashFlow.TestSupport;

/// <summary>Espera ativa por uma condição assíncrona, com prazo. Falha com a última observação para facilitar o diagnóstico.</summary>
public static class Eventually
{
    public static async Task<T> ValueAsync<T>(
        Func<CancellationToken, Task<T>> probe,
        Func<T, bool> accept,
        TimeSpan timeout,
        string description,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(accept);

        var deadline = DateTimeOffset.UtcNow + timeout;
        T last;
        do
        {
            last = await probe(cancellationToken);
            if (accept(last))
            {
                return last;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
        while (DateTimeOffset.UtcNow < deadline);

        throw new TimeoutException($"Condição não satisfeita em {timeout.TotalSeconds:F0} s: {description}. Última observação: {last}.");
    }

    public static Task TrueAsync(Func<CancellationToken, Task<bool>> probe, TimeSpan timeout, string description, CancellationToken cancellationToken = default) =>
        ValueAsync(probe, result => result, timeout, description, cancellationToken);
}
