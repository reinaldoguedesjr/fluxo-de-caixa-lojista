using CashFlow.Consolidation.Api.Errors;
using CashFlow.Consolidation.Application.Balances;
using CashFlow.Consolidation.Application.Balances.GetDailyBalance;
using CashFlow.Consolidation.Application.Balances.GetDailyBalances;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.Consolidation.Api.Endpoints;

/// <summary>Rotas do saldo consolidado (SDD §7.2). Os endpoints só traduzem HTTP; a regra está nos casos de uso.</summary>
internal static class DailyBalanceEndpoints
{
    public static IEndpointRouteBuilder MapDailyBalanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/daily-balances").WithTags("Saldo diário");

        // Data mal formada não passa do binding: com ThrowOnBadRequest vira 400 ProblemDetails.
        group.MapGet("/{date}", GetDayAsync)
            .WithName("GetDailyBalance")
            .WithSummary("Saldo consolidado de um dia, com o acumulado até ele.")
            .WithDescription("Dia sem lançamentos devolve zeros e consolidatedAt nulo. O acumulado inclui todos os dias anteriores.");

        group.MapGet("/", GetPeriodAsync)
            .WithName("GetDailyBalances")
            .WithSummary("Saldos de um período, um item por dia, dias vazios incluídos.")
            .WithDescription("Período fechado de até 366 dias. closingBalance corre desde antes do início do período.");

        return app;
    }

    private static async Task<Ok<DailyBalanceResponse>> GetDayAsync(
        DateOnly date,
        GetDailyBalanceHandler handler,
        CancellationToken cancellationToken)
    {
        var balance = await handler.HandleAsync(new GetDailyBalanceQuery(date), cancellationToken);
        return TypedResults.Ok(balance);
    }

    private static async Task<Results<Ok<DailyBalancesResponse>, ValidationProblem>> GetPeriodAsync(
        [AsParameters] DailyBalancesRequest request,
        GetDailyBalancesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToQuery(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : ResultMapper.ValidationProblem(result.Errors);
    }
}
