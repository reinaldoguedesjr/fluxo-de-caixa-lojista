namespace CashFlow.Management.Application.Entries;

/// <summary>Página de resultados com os metadados necessários para o cliente navegar.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
