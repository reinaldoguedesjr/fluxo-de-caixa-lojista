using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Domain.Entries;

namespace CashFlow.Management.Application.Abstractions;

/// <summary>
/// Porta de persistência dos lançamentos. A implementação grava o lançamento e o evento de integração na mesma
/// transação (Transactional Outbox, ADR-0004); a aplicação nunca fala com o broker.
/// </summary>
public interface IEntryRepository
{
    /// <summary>Grava o lançamento e enfileira o evento na Outbox atomicamente.</summary>
    Task AddAsync(Entry entry, EntryRecordedV1 integrationEvent, string? correlationId, CancellationToken cancellationToken);

    Task<Entry?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<EntryPage> SearchAsync(EntrySearchCriteria criteria, CancellationToken cancellationToken);
}
