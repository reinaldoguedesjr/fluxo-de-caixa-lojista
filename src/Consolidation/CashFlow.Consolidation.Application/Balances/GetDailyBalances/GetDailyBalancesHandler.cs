using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Common;
using FluentValidation;

namespace CashFlow.Consolidation.Application.Balances.GetDailyBalances;

/// <summary>Saldos de um período, um item por dia, com o acumulado correndo desde antes do início (SDD §7.2).</summary>
public sealed class GetDailyBalancesHandler(IValidator<GetDailyBalancesQuery> validator, IDailyBalanceRepository repository)
{
    public async Task<Result<DailyBalancesResponse>> HandleAsync(GetDailyBalancesQuery query, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultOf.Invalid<DailyBalancesResponse>(validation.ToValidationErrors());
        }

        var from = query.From!.Value;
        var to = query.To!.Value;
        var period = await repository.GetPeriodAsync(from, to, cancellationToken);

        return ResultOf.Success(new DailyBalancesResponse(DailyBalanceSeries.Build(from, to, period)));
    }
}
