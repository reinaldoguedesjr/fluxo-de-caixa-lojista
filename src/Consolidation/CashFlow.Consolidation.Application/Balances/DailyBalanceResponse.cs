using CashFlow.Consolidation.Domain.Balances;

namespace CashFlow.Consolidation.Application.Balances;

/// <summary>
/// Saldo de um dia como a API o devolve (SDD §7.2). <paramref name="ClosingBalance"/> é o acumulado de todos os dias
/// até este, inclusive; os demais campos são só do dia. Dia sem lançamentos tem zeros e <c>consolidatedAt</c> nulo.
/// </summary>
public sealed record DailyBalanceResponse(
    DateOnly Date,
    decimal TotalCredits,
    decimal TotalDebits,
    decimal NetAmount,
    decimal ClosingBalance,
    int EntriesCount,
    DateTimeOffset? ConsolidatedAt)
{
    public static DailyBalanceResponse From(DailyBalance balance, decimal closingBalance)
    {
        ArgumentNullException.ThrowIfNull(balance);
        return new DailyBalanceResponse(
            balance.Date,
            balance.TotalCredits,
            balance.TotalDebits,
            balance.NetAmount,
            closingBalance,
            balance.EntriesCount,
            balance.ConsolidatedAt);
    }
}
