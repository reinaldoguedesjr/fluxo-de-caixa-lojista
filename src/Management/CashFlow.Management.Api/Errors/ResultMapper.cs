using CashFlow.BuildingBlocks.Hosting.Errors;
using CashFlow.Management.Application.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.Management.Api.Errors;

/// <summary>Traduz os desfechos dos casos de uso da gestão para as respostas ProblemDetails comuns.</summary>
internal static class ResultMapper
{
    public static ValidationProblem ValidationProblem(IReadOnlyList<ValidationError> errors) =>
        ProblemResults.ValidationProblem(errors.Select(error => KeyValuePair.Create(error.Field, error.Message)));

    public static ProblemHttpResult NotFound(string? message) => ProblemResults.NotFound(message);
}
