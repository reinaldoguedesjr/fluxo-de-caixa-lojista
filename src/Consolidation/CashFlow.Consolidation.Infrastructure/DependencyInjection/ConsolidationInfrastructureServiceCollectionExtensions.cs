using CashFlow.BuildingBlocks.Persistence.Postgres.Health;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.Consolidation.Infrastructure.DependencyInjection;

/// <summary>Registra a persistência e os health checks da consolidação, usados pela API e pelo Worker.</summary>
public static class ConsolidationInfrastructureServiceCollectionExtensions
{
    /// <summary>Tag dos checks que compõem a prontidão (<c>/health/ready</c>).</summary>
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddConsolidationPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
        services.AddSingleton(provider => new DatabaseMigrator(connectionString, ConsolidationMigrations.Target, provider.GetRequiredService<ILogger<DatabaseMigrator>>()));
        services.AddScoped<IDailyBalanceRepository, DailyBalanceRepository>();

        services.AddHealthChecks()
            .Add(new HealthCheckRegistration(
                "postgres",
                provider => new PostgresHealthCheck(provider.GetRequiredService<NpgsqlDataSource>(), ConsolidationMigrations.Target.DisplayName),
                failureStatus: null,
                tags: [ReadinessTag]));

        return services;
    }
}
