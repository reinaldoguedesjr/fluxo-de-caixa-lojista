using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CashFlow.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Respostas ProblemDetails em português. Cada API traduz o resultado dos seus casos de uso para os pares
/// (campo, mensagem) e chama aqui; o formato no fio fica igual nos dois sistemas.
/// </summary>
public static class ProblemResults
{
    public static ValidationProblem ValidationProblem(IEnumerable<KeyValuePair<string, string>> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        var grouped = errors
            .GroupBy(error => error.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Value).ToArray(), StringComparer.Ordinal);

        return TypedResults.ValidationProblem(grouped, title: ProblemTitles.Validation);
    }

    public static ProblemHttpResult NotFound(string? message) =>
        TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: ProblemTitles.NotFound, detail: message);
}
