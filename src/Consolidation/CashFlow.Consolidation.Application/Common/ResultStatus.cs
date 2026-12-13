namespace CashFlow.Consolidation.Application.Common;

/// <summary>Desfecho de um caso de uso. Fluxos esperados (entrada inválida, não encontrado) não lançam exceção.</summary>
public enum ResultStatus
{
    Success,
    Invalid,
    NotFound,
}
