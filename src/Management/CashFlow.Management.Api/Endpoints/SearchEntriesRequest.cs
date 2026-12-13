using CashFlow.Management.Application.Entries.SearchEntries;

namespace CashFlow.Management.Api.Endpoints;

/// <summary>Parâmetros de consulta de <c>GET /api/entries</c>. Ausentes assumem os padrões da aplicação.</summary>
internal sealed record SearchEntriesRequest(DateOnly? From, DateOnly? To, string? Type, int? Page, int? PageSize)
{
    public SearchEntriesQuery ToQuery() =>
        new(From, To, Type, Page ?? 1, PageSize ?? SearchEntriesQuery.DefaultPageSize);
}
