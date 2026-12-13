using CashFlow.Consolidation.Application.Balances.GetDailyBalance;
using CashFlow.Consolidation.Application.Balances.GetDailyBalances;
using CashFlow.Consolidation.Application.Consolidation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace CashFlow.Consolidation.Application.DependencyInjection;

/// <summary>A aplicação registra os próprios casos de uso e validadores; o host fornece as implementações das portas.</summary>
public static class ConsolidationApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddConsolidationApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddValidatorsFromAssembly(typeof(AssemblyMarker).Assembly, ServiceLifetime.Singleton);

        services.AddScoped<ConsolidateEntryHandler>();
        services.AddScoped<GetDailyBalanceHandler>();
        services.AddScoped<GetDailyBalancesHandler>();

        return services;
    }
}
