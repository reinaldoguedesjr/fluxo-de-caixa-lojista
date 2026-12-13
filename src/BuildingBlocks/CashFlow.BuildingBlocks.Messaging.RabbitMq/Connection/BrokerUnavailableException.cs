namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;

/// <summary>
/// Lançada quando o broker não está acessível e a conexão se recusa a tentar de novo antes de <see cref="RetryAt"/>,
/// para que nenhum chamador entre em loop quente contra um broker fora do ar.
/// </summary>
public sealed class BrokerUnavailableException : Exception
{
    public BrokerUnavailableException(string message, DateTimeOffset retryAt, Exception? innerException = null)
        : base(message, innerException)
    {
        RetryAt = retryAt;
    }

    public DateTimeOffset RetryAt { get; }
}
