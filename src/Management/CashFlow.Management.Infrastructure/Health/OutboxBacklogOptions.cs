namespace CashFlow.Management.Infrastructure.Health;

/// <summary>Limiares a partir dos quais o backlog da Outbox passa a reportar Degraded. Seção <c>Health:Outbox</c>.</summary>
public sealed class OutboxBacklogOptions
{
    public const string SectionName = "Health:Outbox";

    public int DegradedAfterPendingMessages { get; set; } = 1_000;

    public int DegradedAfterOldestPendingSeconds { get; set; } = 60;
}
