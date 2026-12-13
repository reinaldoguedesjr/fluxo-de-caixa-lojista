namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Projeção do claim, no formato que o Npgsql devolve (<c>timestamptz</c> como <see cref="DateTime"/> UTC).</summary>
internal sealed record OutboxRow(
    long Id,
    Guid MessageId,
    string MessageType,
    string Payload,
    string? CorrelationId,
    DateTime OccurredAt,
    int Attempts,
    string? TraceParent)
{
    public OutboxMessage ToMessage() =>
        new(Id, MessageId, MessageType, Payload, CorrelationId, new DateTimeOffset(DateTime.SpecifyKind(OccurredAt, DateTimeKind.Utc)), Attempts, TraceParent);
}
