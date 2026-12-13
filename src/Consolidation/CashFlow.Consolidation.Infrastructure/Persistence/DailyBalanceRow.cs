namespace CashFlow.Consolidation.Infrastructure.Persistence;

/// <summary>
/// Linha de <c>consolidation.daily_balances</c> como o Npgsql a devolve: <c>date</c> chega como <see cref="DateOnly"/>
/// e <c>timestamptz</c> como <see cref="DateTime"/> em UTC. A conversão para o domínio acontece no repositório.
/// </summary>
internal sealed record DailyBalanceRow(DateOnly EntryDate, decimal TotalCredits, decimal TotalDebits, int EntriesCount, DateTime UpdatedAt);
