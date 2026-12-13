using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Infrastructure.Health;
using CashFlow.Management.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.Management.Infrastructure.DependencyInjection;

/// <summary>Registra persistência e health checks da gestão. A mensageria (relay e publisher) entra na etapa 3.</summary>
public static class ManagementInfrastructureServiceCollectionExtensions
{
    /// <summary>Tag dos checks que compõem a prontidão (<c>/health/ready</c>).</summary>
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddManagementPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
        services.AddSingleton(provider => new DatabaseMigrator(connectionString, provider.GetRequiredService<ILogger<DatabaseMigrator>>()));
        services.AddScoped<IEntryRepository, EntryRepository>();

        services.AddOptions<OutboxBacklogOptions>();
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", tags: [ReadinessTag])
            .AddCheck<OutboxBacklogHealthCheck>("outbox-backlog");

        return services;
    }
}
