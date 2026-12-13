namespace CashFlow.Consolidation.Application.Balances.GetDailyBalance;

/// <summary>Saldo de um único dia. A data chega já convertida pela borda; data mal formada é rejeitada lá.</summary>
public sealed record GetDailyBalanceQuery(DateOnly Date);
