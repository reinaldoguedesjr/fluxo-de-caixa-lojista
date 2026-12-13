using CashFlow.BuildingBlocks.Hosting.Errors;
using CashFlow.Consolidation.Application.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.Consolidation.Api.Errors;

/// <summary>Traduz os desfechos dos casos de uso da consolidação para as respostas ProblemDetails comuns.</summary>
internal static class ResultMapper
{
    public static ValidationProblem ValidationProblem(IReadOnlyList<ValidationError> errors) =>
        ProblemResults.ValidationProblem(errors.Select(error => KeyValuePair.Create(error.Field, error.Message)));
}
