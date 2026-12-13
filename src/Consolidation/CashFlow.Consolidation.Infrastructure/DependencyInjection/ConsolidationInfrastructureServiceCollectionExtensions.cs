using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Persistence.Postgres.Health;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Infrastructure.Diagnostics;
using CashFlow.Consolidation.Infrastructure.Health;
using CashFlow.Consolidation.Infrastructure.Messaging;
using CashFlow.Consolidation.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.Consolidation.Infrastructure.DependencyInjection;

/// <summary>Registra persistência, consumidor e health checks da consolidação. A API usa só a persistência; o Worker, ambos.</summary>
public static class ConsolidationInfrastructureServiceCollectionExtensions
{
    /// <summary>Tag dos checks que compõem a prontidão (<c>/health/ready</c>).</summary>
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddConsolidationPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(new ConsolidationDatabase(connectionString));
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

    /// <summary>Conexão com o RabbitMQ, consumidor de <c>entry.recorded.v1</c> como serviço hospedado, seus health checks e gauges.</summary>
    public static IServiceCollection AddConsolidationMessaging(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<RabbitMqOptions>()
            .Validate(options => options.IsValid(), "Configuração 'RabbitMq' inválida: host, porta, usuário, vhost e tempos precisam ser positivos e coerentes.")
            .ValidateOnStart();
        services.AddOptions<ConsumerOptions>()
            .Validate(options => options.IsValid(), "Configuração 'Consumer' inválida: prefetch precisa ser maior ou igual ao dispatch e os tempos precisam ser positivos e coerentes.")
            .ValidateOnStart();

        services.TryAddSingleton<MessagingMetrics>();
        services.TryAddSingleton<RabbitMqConnection>();
        services.AddSingleton<ConsumerStatus>();
        services.AddSingleton<ConsolidationMetrics>();
        services.AddSingleton<IInfrastructureProbe, PostgresProbe>();
        services.AddHostedService<EntryRecordedConsumer>();

        services.AddHealthChecks()
            .AddCheck<ConsumerHealthCheck>("consumer", tags: [ReadinessTag])
            .AddCheck<DeadLetterQueueHealthCheck>("dlq");

        return services;
    }
}
