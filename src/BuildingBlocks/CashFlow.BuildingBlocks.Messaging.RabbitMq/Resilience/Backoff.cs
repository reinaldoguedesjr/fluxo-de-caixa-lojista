namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;

/// <summary>
/// Backoff exponencial com teto e jitter: 1 s, 2 s, 4 s, ... até o máximo, cada valor variado em ±<c>jitterRatio</c>
/// para que réplicas não tentem em sincronia. Não é thread-safe: cada dono (conexão, relay) tem a sua instância.
/// </summary>
public sealed class Backoff
{
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maxDelay;
    private readonly double _jitterRatio;
    private readonly Random _random;

    public Backoff(TimeSpan initialDelay, TimeSpan maxDelay, double jitterRatio = 0.2, Random? random = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(initialDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDelay, initialDelay);
        ArgumentOutOfRangeException.ThrowIfNegative(jitterRatio);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jitterRatio, 1d);

        _initialDelay = initialDelay;
        _maxDelay = maxDelay;
        _jitterRatio = jitterRatio;
        _random = random ?? Random.Shared;
    }

    /// <summary>Quantas falhas consecutivas já foram contadas desde o último <see cref="Reset"/>.</summary>
    public int Failures { get; private set; }

    /// <summary>Registra mais uma falha e devolve quanto esperar antes da próxima tentativa.</summary>
    public TimeSpan Next()
    {
        var exponent = Math.Min(Failures, 20);
        Failures++;

        var baseMilliseconds = Math.Min(_initialDelay.TotalMilliseconds * Math.Pow(2, exponent), _maxDelay.TotalMilliseconds);
        var jitter = 1 + (((_random.NextDouble() * 2) - 1) * _jitterRatio);
        var withJitter = Math.Clamp(baseMilliseconds * jitter, _initialDelay.TotalMilliseconds * (1 - _jitterRatio), _maxDelay.TotalMilliseconds);

        return TimeSpan.FromMilliseconds(withJitter);
    }

    public void Reset() => Failures = 0;
}
