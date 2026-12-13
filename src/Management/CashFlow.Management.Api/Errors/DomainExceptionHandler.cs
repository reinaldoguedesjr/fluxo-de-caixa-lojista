using CashFlow.BuildingBlocks.Hosting.Errors;
using CashFlow.Management.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace CashFlow.Management.Api.Errors;

/// <summary>
/// Invariante de domínio que escapou da validação de borda vira 400 apontando o campo. Só trata exceções do domínio
/// da gestão; o resto segue para o <c>ApiExceptionHandler</c> comum, registrado depois deste.
/// </summary>
internal sealed class DomainExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not EntryValidationException domain)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ValidationProblemDetails(new Dictionary<string, string[]> { [domain.Field] = [domain.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = ProblemTitles.Validation,
            },
        });
    }
}
