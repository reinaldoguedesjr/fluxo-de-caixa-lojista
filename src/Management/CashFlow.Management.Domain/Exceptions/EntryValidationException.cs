namespace CashFlow.Management.Domain.Exceptions;

/// <summary>Invariante de lançamento violada. Carrega o campo ofensor para a resposta HTTP apontar onde está o erro.</summary>
public sealed class EntryValidationException : DomainException
{
    public EntryValidationException(string field, string message)
        : base(message)
    {
        Field = field;
    }

    /// <summary>Nome do campo como exposto na API (por exemplo <c>amount</c>).</summary>
    public string Field { get; }
}
