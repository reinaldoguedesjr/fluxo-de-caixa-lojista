namespace CashFlow.Management.Application.Entries.SearchEntries;

/// <summary>Filtros opcionais e paginação da listagem. Página começa em 1; tamanho padrão 50, máximo 200.</summary>
public sealed record SearchEntriesQuery(DateOnly? From, DateOnly? To, string? Type, int Page = 1, int PageSize = SearchEntriesQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}
