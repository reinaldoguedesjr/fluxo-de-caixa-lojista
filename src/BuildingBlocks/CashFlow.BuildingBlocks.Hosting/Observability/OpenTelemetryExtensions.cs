using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace CashFlow.BuildingBlocks.Hosting.Observability;

/// <summary>
/// Métricas e traces iguais em todos os hosts (SDD §11): instrumentação do ASP.NET Core, do HttpClient, do runtime e
/// do Npgsql, mais os medidores e as fontes de atividade do próprio sistema (<c>CashFlow.*</c>). A exportação por OTLP
/// só liga quando <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> está definida; sem ela, os instrumentos existem e custam quase
/// nada, e os testes podem observá-los em processo.
/// </summary>
public static class OpenTelemetryExtensions
{
    public const string OtlpEndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Prefixo dos medidores e das fontes de atividade do sistema; o curinga cobre os dois contextos e os BuildingBlocks.</summary>
    public const string InstrumentationPattern = "CashFlow.*";

    public static IHostApplicationBuilder AddCashFlowOpenTelemetry(this IHostApplicationBuilder builder, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var version = typeof(OpenTelemetryExtensions).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        var openTelemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceNamespace: "cashflow", serviceVersion: version, serviceInstanceId: Environment.MachineName))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddNpgsqlInstrumentation()
                .AddMeter(InstrumentationPattern))
            .WithTracing(tracing => tracing
                // As sondas de saúde rodam a cada poucos segundos e só poluiriam os traces.
                .AddAspNetCoreInstrumentation(options => options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddSource(InstrumentationPattern)
                // Antes do exportador: SQL do relay, dos health checks e do amostrador, sem pai, não vira trace.
                .AddProcessor(new RootDatabaseSpanFilter()));

        // Mensagem já formatada no corpo do log e escopos (CorrelationId, MessageId) como atributos: o Serilog repassa
        // o evento ao provedor com o template, e sem isto o destino mostraria "{Host}:{Port}" em vez dos valores.
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointVariable]))
        {
            // Métricas, traces e logs (via provedor de log do OpenTelemetry) para o mesmo destino OTLP.
            openTelemetry.UseOtlpExporter();
        }

        return builder;
    }
}
