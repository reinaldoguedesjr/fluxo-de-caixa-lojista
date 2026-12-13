namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Uma linha de <c>outbox_messages</c> reivindicada pelo relay para uma tentativa de publicação.</summary>
/// <param name="Attempts">Tentativas já contadas, incluindo a atual: a reivindicação incrementa o contador.</param>
public sealed record OutboxMessage(
    long Id,
    Guid MessageId,
    string MessageType,
    string Payload,
    string? CorrelationId,
    DateTimeOffset OccurredAt,
    int Attempts);
