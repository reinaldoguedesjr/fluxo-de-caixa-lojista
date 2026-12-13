using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Calendar;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Domain.Entries;
using FluentValidation;

namespace CashFlow.Management.Application.Entries.RecordEntry;

/// <summary>
/// Caso de uso de registro de lançamento: valida a forma, cria a entidade, monta o evento de integração e pede ao
/// repositório para gravar os dois na mesma transação. Não publica nada: isso é trabalho do relay da Outbox.
/// </summary>
public sealed class RecordEntryHandler(
    IValidator<RecordEntryCommand> validator,
    IEntryRepository repository,
    IBusinessCalendar calendar,
    ICorrelationContext correlationContext,
    TimeProvider timeProvider)
{
    public async Task<Result<EntryResponse>> HandleAsync(RecordEntryCommand command, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultOf.Invalid<EntryResponse>(validation.ToValidationErrors());
        }

        var type = EntryTypeParser.Parse(command.Type);
        var entry = Entry.Record(type, command.Amount!.Value, command.Date!.Value, command.Description, calendar.Today(), timeProvider.GetUtcNow());

        var integrationEvent = new EntryRecordedV1(
            EventId: Guid.CreateVersion7(entry.CreatedAt),
            EntryId: entry.Id,
            Type: entry.Type.ToString(),
            Amount: entry.Amount,
            EntryDate: entry.Date,
            OccurredAt: entry.CreatedAt);

        await repository.AddAsync(entry, integrationEvent, correlationContext.CorrelationId, cancellationToken);

        return ResultOf.Success(EntryResponse.FromEntry(entry));
    }
}
