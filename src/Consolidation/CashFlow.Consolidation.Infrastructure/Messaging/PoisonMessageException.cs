namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// A entrega não pode virar um evento: tipo desconhecido, <c>message_id</c> ausente, corpo que não é JSON ou JSON que
/// não respeita o contrato. Repetir não ajuda; o consumidor a envia à DLQ com o motivo no log.
/// </summary>
public sealed class PoisonMessageException : Exception
{
    public PoisonMessageException(string message)
        : base(message)
    {
    }

    public PoisonMessageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
