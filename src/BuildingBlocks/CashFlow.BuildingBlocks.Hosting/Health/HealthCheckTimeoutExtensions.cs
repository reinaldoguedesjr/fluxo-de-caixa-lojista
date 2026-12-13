using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CashFlow.BuildingBlocks.Hosting.Health;

/// <summary>
/// Prazo máximo de cada health check. Sem ele, um check que espera a infraestrutura responder (resolução de nome de um
/// container parado, conexão que não é recusada) deixa <c>/health</c> lento exatamente quando ele mais importa: a
/// sonda do orquestrador expira antes da resposta e o diagnóstico fica indisponível. Estourado o prazo, o check
/// reporta Unhealthy e os demais continuam respondendo.
/// </summary>
public static class HealthCheckTimeoutExtensions
{
    /// <summary>Abaixo dos 3 s da sonda do Docker e das sondas típicas de orquestradores.</summary>
    public static TimeSpan DefaultTimeout => TimeSpan.FromSeconds(2);

    /// <summary>Aplica o prazo a todo check registrado sem prazo próprio, inclusive aos registrados depois desta chamada.</summary>
    public static IServiceCollection AddCashFlowHealthCheckTimeout(this IServiceCollection services, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var limit = timeout ?? DefaultTimeout;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);

        services.PostConfigure<HealthCheckServiceOptions>(options =>
        {
            foreach (var registration in options.Registrations)
            {
                if (registration.Timeout == Timeout.InfiniteTimeSpan)
                {
                    registration.Timeout = limit;
                }
            }
        });

        return services;
    }
}
