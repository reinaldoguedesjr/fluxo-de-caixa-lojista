using CashFlow.Consolidation.Application.Abstractions;

namespace CashFlow.Consolidation.Application.Balances.GetDailyBalance;

/// <summary>Saldo de um dia com o acumulado até ele. Dia sem lançamentos devolve zeros, não 404 (CA-06).</summary>
public sealed class GetDailyBalanceHandler(IDailyBalanceRepository repository)
{
    public async Task<DailyBalanceResponse> HandleAsync(GetDailyBalanceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var period = await repository.GetPeriodAsync(query.Date, query.Date, cancellationToken);
        return DailyBalanceSeries.Build(query.Date, query.Date, period)[0];
    }
}
