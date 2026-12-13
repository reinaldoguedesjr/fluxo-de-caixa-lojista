namespace CashFlow.BuildingBlocks.Hosting.Errors;

/// <summary>Títulos dos ProblemDetails, iguais nas duas APIs para que um cliente trate os erros de um jeito só.</summary>
public static class ProblemTitles
{
    public const string Validation = "Requisição inválida";
    public const string NotFound = "Recurso não encontrado";
    public const string Unexpected = "Erro interno";
}
