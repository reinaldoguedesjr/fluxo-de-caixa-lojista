using CashFlow.Management.Application.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.Management.Api.Errors;

/// <summary>Traduz os desfechos dos casos de uso para respostas HTTP com ProblemDetails em português.</summary>
internal static class ResultMapper
{
    public const string ValidationTitle = "Requisição inválida";
    public const string NotFoundTitle = "Recurso não encontrado";

    public static ValidationProblem ValidationProblem(IReadOnlyList<ValidationError> errors)
    {
        var grouped = errors
            .GroupBy(error => error.Field, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Message).ToArray(), StringComparer.Ordinal);

        return TypedResults.ValidationProblem(grouped, title: ValidationTitle);
    }

    public static ProblemHttpResult NotFound(string? message) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundTitle, detail: message);
}
