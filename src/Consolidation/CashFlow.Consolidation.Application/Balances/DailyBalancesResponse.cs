namespace CashFlow.Consolidation.Application.Balances;

/// <summary>Saldos de um período, um item por dia, dias sem lançamentos incluídos (SDD §7.2).</summary>
public sealed record DailyBalancesResponse(IReadOnlyList<DailyBalanceResponse> Items);
