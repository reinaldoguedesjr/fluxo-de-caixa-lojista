namespace CashFlow.Management.Domain.Exceptions;

/// <summary>
/// Base das violações de regra de negócio. A aplicação valida a forma dos dados antes de chegar ao domínio, então
/// uma exceção deste tipo em produção indica que a borda deixou passar algo; o host a traduz para 400 mesmo assim.
/// </summary>
public abstract class DomainException : Exception
{
    protected DomainException(string message)
        : base(message)
    {
    }

    protected DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
