namespace CashFlow.Management.Infrastructure.Persistence;

/// <summary>
/// Linha de <c>management.entries</c> como o Npgsql a devolve: <c>date</c> chega como <see cref="DateOnly"/> e
/// <c>timestamptz</c> como <see cref="DateTime"/> em UTC. A conversão para os tipos do domínio acontece em um só
/// lugar, no repositório.
/// </summary>
internal sealed record EntryRow(Guid PublicId, string Type, decimal Amount, DateOnly EntryDate, string? Description, DateTime CreatedAt);
