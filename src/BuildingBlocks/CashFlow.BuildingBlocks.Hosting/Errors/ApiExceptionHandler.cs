using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace CashFlow.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Última barreira de erros, igual nas duas APIs. Corpo ilegível ou parâmetro que não converte vira 400 apontando o
/// caminho JSON do problema; qualquer outra coisa vira 500 sem detalhes internos, com o erro registrado no log.
/// Exceções de domínio de cada contexto são tratadas por um handler próprio, registrado antes deste.
/// </summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        ProblemDetails problem = exception switch
        {
            BadHttpRequestException badRequest => BadRequest(badRequest),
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
            Title = ProblemTitles.Validation,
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
        HostingLog.UnexpectedError(logger, exception);
        return new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = ProblemTitles.Unexpected,
            Detail = "Ocorreu um erro inesperado. Use o X-Correlation-Id da resposta ao reportar.",
        };
    }
}
