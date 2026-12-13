using CashFlow.Management.Infrastructure.DependencyInjection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace CashFlow.Management.Api.Health;

/// <summary>
/// Três sondas com significados distintos: <c>live</c> diz que o processo responde; <c>ready</c> diz que a gestão
/// consegue atender, e depende só do PostgreSQL; <c>/health</c> agrega tudo, inclusive o backlog da Outbox, para
/// diagnóstico. Broker fora do ar nunca tira a gestão de <c>ready</c> (RNF-1).
/// </summary>
internal static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains(ManagementInfrastructureServiceCollectionExtensions.ReadinessTag),
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = HealthResponseWriter.WriteAsync,
        }).WithTags("Saúde");

        return app;
    }
}
