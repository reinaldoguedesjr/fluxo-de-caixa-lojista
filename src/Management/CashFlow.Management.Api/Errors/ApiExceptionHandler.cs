using System.Text.Json;
using CashFlow.Management.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace CashFlow.Management.Api.Errors;

/// <summary>
/// Última barreira de erros. Corpo ilegível vira 400 apontando o caminho JSON do problema; invariante de domínio que
/// escapou da validação de borda vira 400 com o campo; qualquer outra coisa vira 500 sem detalhes internos, com o
/// erro registrado no log.
/// </summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem = exception switch
        {
            BadHttpRequestException badRequest => BadRequest(badRequest),
            EntryValidationException domain => new ValidationProblemDetails(new Dictionary<string, string[]> { [domain.Field] = [domain.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = ResultMapper.ValidationTitle,
            },
            _ => Unexpected(exception),
        };

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static ValidationProblemDetails BadRequest(BadHttpRequestException exception)
    {
        var problem = new ValidationProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = ResultMapper.ValidationTitle,
            Detail = "Não foi possível ler a requisição. Verifique o formato do corpo e dos parâmetros.",
        };

        if (exception.InnerException is JsonException { Path: { Length: > 0 } path })
        {
            // "$.amount" vira "amount"; caminhos aninhados ficam como estão.
            var field = path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : path;
            problem.Errors[field] = ["Valor em formato inválido."];
        }

        return problem;
    }

    private ProblemDetails Unexpected(Exception exception)
    {
        ApiLog.UnexpectedError(logger, exception);
        return new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Erro interno",
            Detail = "Ocorreu um erro inesperado. Use o X-Correlation-Id da resposta ao reportar.",
        };
    }
}
