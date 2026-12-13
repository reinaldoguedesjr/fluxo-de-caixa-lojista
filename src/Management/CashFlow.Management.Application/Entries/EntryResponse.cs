using CashFlow.Management.Domain.Entries;

namespace CashFlow.Management.Application.Entries;

/// <summary>Representação de um lançamento devolvida pela API.</summary>
public sealed record EntryResponse(Guid Id, string Type, decimal Amount, DateOnly Date, string? Description, DateTimeOffset CreatedAt)
{
    public static EntryResponse FromEntry(Entry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new EntryResponse(entry.Id, entry.Type.ToString(), entry.Amount, entry.Date, entry.Description, entry.CreatedAt);
    }
}
