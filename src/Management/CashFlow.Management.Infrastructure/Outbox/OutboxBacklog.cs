namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Retrato do atraso da Outbox: quantas mensagens aguardam publicação e desde quando a mais antiga espera.</summary>
public sealed record OutboxBacklog(long Pending, DateTimeOffset? OldestCreatedAt)
{
    public static OutboxBacklog Empty { get; } = new(0, null);

    /// <summary>Idade da mensagem pendente mais antiga, em segundos; zero sem pendências.</summary>
    public double OldestPendingSeconds(DateTimeOffset now) =>
        OldestCreatedAt is { } oldest ? Math.Max(0, (now - oldest).TotalSeconds) : 0d;
}
