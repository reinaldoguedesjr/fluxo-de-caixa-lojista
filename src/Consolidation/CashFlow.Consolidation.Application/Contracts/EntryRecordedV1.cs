namespace CashFlow.Consolidation.Application.Contracts;

/// <summary>
/// Evento de integração recebido quando um lançamento é registrado na gestão. Esta é a cópia do consumidor; a gestão
/// tem a sua, e um teste de contrato garante que as duas continuam compatíveis (SDD §5, decisão D8). Desserializado de
/// forma estrita: campo ausente ou nulo é mensagem inválida, nunca um valor padrão.
/// </summary>
/// <param name="EventId">Identificador único do evento; é o <c>MessageId</c> AMQP e a chave da inbox.</param>
/// <param name="EntryId">Identificador público do lançamento na gestão; segunda chave de unicidade da inbox.</param>
/// <param name="Type">"Credit" ou "Debit", como texto.</param>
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
    /// <summary>Routing key e cabeçalho <c>Type</c> AMQP aceitos por este consumidor.</summary>
    public const string MessageType = "entry.recorded.v1";
}
