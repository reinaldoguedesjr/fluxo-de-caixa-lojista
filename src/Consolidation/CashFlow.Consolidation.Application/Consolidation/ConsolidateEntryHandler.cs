using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Common;
using CashFlow.Consolidation.Application.Contracts;
using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Entries;
using CashFlow.Consolidation.Domain.Exceptions;

namespace CashFlow.Consolidation.Application.Consolidation;

/// <summary>
/// Caso de uso do consumidor: traduz o evento em um lançamento a consolidar, validando as invariantes, e pede ao
/// repositório para aplicá-lo uma única vez. Qualquer <see cref="ConsolidationException"/> daqui significa mensagem
/// inválida; falhas de infraestrutura sobem como estão para o consumidor classificar.
/// </summary>
public sealed class ConsolidateEntryHandler(IDailyBalanceRepository repository)
{
    public Task<ConsolidationOutcome> HandleAsync(EntryRecordedV1 integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        if (integrationEvent.EventId == Guid.Empty)
        {
            throw new BalanceEntryValidationException("eventId", "O identificador do evento é obrigatório.");
        }

        if (!EntryTypeParser.TryParse(integrationEvent.Type, out var type))
        {
            throw new BalanceEntryValidationException(BalanceRules.TypeField, $"Tipo de lançamento desconhecido: '{integrationEvent.Type}'.");
        }

        var entry = BalanceEntry.Create(integrationEvent.EntryId, type, integrationEvent.Amount, integrationEvent.EntryDate);
        return repository.ApplyOnceAsync(integrationEvent.EventId, entry, cancellationToken);
    }
}
