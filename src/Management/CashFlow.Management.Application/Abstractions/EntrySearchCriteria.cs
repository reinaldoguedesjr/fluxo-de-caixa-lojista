using CashFlow.Management.Domain.Entries;

namespace CashFlow.Management.Application.Abstractions;

/// <summary>Filtros e paginação já validados para a consulta de lançamentos.</summary>
public sealed record EntrySearchCriteria(DateOnly? From, DateOnly? To, EntryType? Type, int Page, int PageSize)
{
    /// <summary>Quantidade de itens a pular, derivada da página (base 1).</summary>
    public int Offset => (Page - 1) * PageSize;
}
