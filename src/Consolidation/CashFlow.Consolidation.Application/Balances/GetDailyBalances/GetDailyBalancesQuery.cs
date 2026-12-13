namespace CashFlow.Consolidation.Application.Balances.GetDailyBalances;

/// <summary>Saldos de um período fechado. As duas datas são obrigatórias; o período vai até 366 dias (SDD §7.2).</summary>
public sealed record GetDailyBalancesQuery(DateOnly? From, DateOnly? To);
