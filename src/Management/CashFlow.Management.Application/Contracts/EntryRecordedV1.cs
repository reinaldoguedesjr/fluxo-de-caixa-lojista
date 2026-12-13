namespace CashFlow.Management.Application.Contracts;

/// <summary>
/// Evento de integração publicado quando um lançamento é registrado. Esta é a cópia do produtor; a consolidação tem
/// a sua, e um teste de contrato garante que as duas continuam compatíveis (SDD §5, decisão D8). Mudança incompatível
/// gera <c>entry.recorded.v2</c>, nunca altera este tipo.
/// </summary>
/// <param name="EventId">Identificador único do evento; vira o <c>MessageId</c> AMQP e a chave da inbox do consumidor.</param>
/// <param name="EntryId">Identificador público do lançamento.</param>
/// <param name="Type">"Credit" ou "Debit", como texto, para o contrato não depender de valores numéricos do enum.</param>
/// <param name="Amount">Valor positivo com duas casas.</param>
/// <param name="EntryDate">Data contábil do lançamento.</param>
/// <param name="OccurredAt">Instante do registro em UTC.</param>
public sealed record EntryRecordedV1(
    Guid EventId,
    Guid EntryId,
    string Type,
    decimal Amount,
    DateOnly EntryDate,
    DateTimeOffset OccurredAt)
{
    /// <summary>Routing key e cabeçalho <c>Type</c> AMQP.</summary>
    public const string MessageType = "entry.recorded.v1";
}
