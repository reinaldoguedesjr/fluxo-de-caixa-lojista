namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Publicação que não foi confirmada pelo broker, já classificada para o relay decidir entre seguir e pausar.</summary>
public sealed class OutboxPublishException : Exception
{
    public OutboxPublishException(PublishFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public PublishFailureKind Kind { get; }

    /// <summary>Falhas que não dizem respeito à mensagem em si, e sim ao broker: não adianta tentar as demais do lote.</summary>
    public bool PausesRelay => Kind != PublishFailureKind.Unroutable;
}
