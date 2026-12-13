using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace CashFlow.BuildingBlocks.Hosting.Correlation;

/// <summary>
/// Lê <c>X-Correlation-Id</c> da requisição ou gera um, devolve-o na resposta e o coloca no contexto de log e no
/// <see cref="CorrelationContext"/> da requisição. Valores fora do padrão são descartados e substituídos, para que um
/// cliente não injete texto arbitrário nos logs nem no evento.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";
    private const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context, CorrelationContext correlationContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(correlationContext);

        var correlationId = ResolveCorrelationId(context.Request.Headers[HeaderName]);
        correlationContext.CorrelationId = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }

    public static string ResolveCorrelationId(string? requested) =>
        IsAcceptable(requested) ? requested! : Guid.CreateVersion7().ToString();

    private static bool IsAcceptable(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= MaxLength
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':');
}
