using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace CashFlow.BuildingBlocks.Hosting.Health;

/// <summary>
/// Três sondas com significados distintos: <c>live</c> diz que o processo responde; <c>ready</c> diz que o host
/// consegue atender e inclui só os checks marcados com a tag de prontidão; <c>/health</c> agrega tudo, para
/// diagnóstico. Cada host decide o que entra em <c>ready</c>: na gestão, só o PostgreSQL (RNF-1).
/// </summary>
public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app, string readinessTag)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(readinessTag);

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(readinessTag),
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        return app;
    }
}
