namespace CashFlow.Management.Application.Abstractions;

/// <summary>
/// Identificador de correlação da requisição corrente. O host o lê do cabeçalho <c>X-Correlation-Id</c> (ou gera um)
/// e a aplicação o propaga para o evento, de modo que um lançamento possa ser seguido até a consolidação pelos logs.
/// </summary>
public interface ICorrelationContext
{
    string? CorrelationId { get; }
}
