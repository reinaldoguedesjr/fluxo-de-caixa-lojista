using CashFlow.Management.Domain.Entries;

namespace CashFlow.Management.Application.Abstractions;

/// <summary>Uma página de lançamentos e o total que a consulta encontraria sem paginação.</summary>
public sealed record EntryPage(IReadOnlyList<Entry> Items, int TotalCount);
