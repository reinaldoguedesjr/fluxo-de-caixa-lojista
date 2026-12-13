using CashFlow.Management.Api.Errors;
using CashFlow.Management.Application.Entries;
using CashFlow.Management.Application.Entries.GetEntryById;
using CashFlow.Management.Application.Entries.RecordEntry;
using CashFlow.Management.Application.Entries.SearchEntries;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.Management.Api.Endpoints;

/// <summary>Rotas de lançamentos (SDD §7.1). Os endpoints só traduzem HTTP; a regra está nos casos de uso.</summary>
internal static class EntryEndpoints
{
    public static IEndpointRouteBuilder MapEntryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/entries").WithTags("Lançamentos");

        group.MapPost("/", RecordAsync)
            .WithName("RecordEntry")
            .WithSummary("Registra um crédito ou débito.")
            .WithDescription("Grava o lançamento e enfileira o evento de consolidação na mesma transação. O saldo diário reflete o lançamento de forma eventual.");

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName("GetEntryById")
            .WithSummary("Consulta um lançamento pelo identificador.");

        group.MapGet("/", SearchAsync)
            .WithName("SearchEntries")
            .WithSummary("Lista lançamentos com filtros opcionais de período e tipo, paginados.");

        return app;
    }

    private static async Task<Results<Created<EntryResponse>, ValidationProblem>> RecordAsync(
        RecordEntryCommand command,
        RecordEntryHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(command, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"/api/entries/{result.Value.Id}", result.Value)
            : ResultMapper.ValidationProblem(result.Errors);
    }

    private static async Task<Results<Ok<EntryResponse>, ProblemHttpResult>> GetByIdAsync(
        Guid id,
        GetEntryByIdHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new GetEntryByIdQuery(id), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : ResultMapper.NotFound(result.Message);
    }

    private static async Task<Results<Ok<PagedResponse<EntryResponse>>, ValidationProblem>> SearchAsync(
        [AsParameters] SearchEntriesRequest request,
        SearchEntriesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request.ToQuery(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : ResultMapper.ValidationProblem(result.Errors);
    }
}
