namespace CashFlow.Consolidation.Domain.Exceptions;

/// <summary>Invariante de um lançamento a consolidar violada. Carrega o campo ofensor para o log e a DLQ apontarem onde está o erro.</summary>
public sealed class BalanceEntryValidationException : ConsolidationException
{
    public BalanceEntryValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome do campo como aparece no evento (por exemplo <c>amount</c>).</summary>
    public string Field { get; }
}
