using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Formatting.Compact;

namespace CashFlow.BuildingBlocks.Hosting.Logging;

/// <summary>
/// Configuração de log igual em todos os hosts: JSON compacto no console, lido de <c>appsettings</c>, com a
/// propriedade <c>Service</c> para distinguir os processos quando os logs se juntam.
/// </summary>
public static class CashFlowSerilog
{
    /// <summary>Logger usado até o host existir, para registrar falhas da própria inicialização.</summary>
    public static Serilog.ILogger CreateBootstrapLogger() =>
        new LoggerConfiguration()
            .WriteTo.Console(new CompactJsonFormatter())
            .CreateBootstrapLogger();

    /// <summary>
    /// Logger próprio do host, descartado com ele. O estático fica como logger de bootstrap, o que permite hospedar
    /// mais de uma instância no mesmo processo (testes de integração em paralelo).
    /// </summary>
    public static IHostBuilder UseCashFlowSerilog(this IHostBuilder host, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        return host.UseSerilog(
            (context, services, configuration) => configuration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Service", serviceName)
                .WriteTo.Console(new CompactJsonFormatter()),
            preserveStaticLogger: true);
    }
}
