namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Uma linha de <c>outbox_messages</c> reivindicada pelo relay para uma tentativa de publicação.</summary>
/// <param name="Attempts">Tentativas já contadas, incluindo a atual: a reivindicação incrementa o contador.</param>
/// <param name="TraceParent"><c>traceparent</c> W3C da requisição de origem, ou nulo se não havia trace ativo.</param>
public sealed record OutboxMessage(
    long Id,
    Guid MessageId,
    string MessageType,
    string Payload,
    string? CorrelationId,
    DateTimeOffset OccurredAt,
    int Attempts,
    string? TraceParent = null);
