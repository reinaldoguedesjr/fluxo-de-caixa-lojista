using CashFlow.Consolidation.Application.Balances.GetDailyBalances;

namespace CashFlow.Consolidation.Api.Endpoints;

/// <summary>Parâmetros de consulta de <c>GET /api/daily-balances</c>. A obrigatoriedade é verificada pelo validador, com ProblemDetails.</summary>
internal sealed record DailyBalancesRequest(DateOnly? From, DateOnly? To)
{
    public GetDailyBalancesQuery ToQuery() => new(From, To);
}
