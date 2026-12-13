namespace CashFlow.Consolidation.Domain.Exceptions;

/// <summary>
/// Base das violações de regra de negócio da consolidação. Um evento que viole uma invariante é uma mensagem inválida:
/// repetir a entrega não muda o resultado, então o consumidor a classifica como poison e a envia à DLQ.
/// </summary>
public abstract class ConsolidationException : Exception
{
    protected ConsolidationException(string message)
        : base(message)
    {
    }

    protected ConsolidationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
