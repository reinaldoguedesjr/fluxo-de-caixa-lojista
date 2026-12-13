namespace CashFlow.Consolidation.Application.Common;

/// <summary>Erro de validação apontando o campo, com o nome em camelCase como aparece no JSON da API.</summary>
public sealed record ValidationError(string Field, string Message);
