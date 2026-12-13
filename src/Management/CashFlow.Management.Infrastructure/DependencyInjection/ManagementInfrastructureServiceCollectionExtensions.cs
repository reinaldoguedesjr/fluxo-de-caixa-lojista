using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Persistence.Postgres.Health;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Health;
using CashFlow.Management.Infrastructure.Messaging;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.Management.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.Management.Infrastructure.DependencyInjection;

/// <summary>Registra persistência, mensageria e health checks da gestão. O host liga as seções de configuração às opções.</summary>
public static class ManagementInfrastructureServiceCollectionExtensions
{
    /// <summary>Tag dos checks que compõem a prontidão (<c>/health/ready</c>).</summary>
    public const string ReadinessTag = "ready";

    public static IServiceCollection AddManagementPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
        services.AddSingleton(provider => new DatabaseMigrator(connectionString, ManagementMigrations.Target, provider.GetRequiredService<ILogger<DatabaseMigrator>>()));
        services.TryAddSingleton<OutboxSignal>();
        services.TryAddSingleton<ManagementMetrics>();
        services.AddScoped<IEntryRepository, EntryRepository>();

        // A Outbox é persistência: o relay (mensageria) a lê, e o health check e os gauges medem seu atraso.
        services.TryAddSingleton<IOutboxStore, OutboxStore>();
        services.TryAddSingleton<OutboxBacklogSnapshot>();
        services.AddOptions<OutboxBacklogOptions>()
            .Validate(options => options.SampleInterval > TimeSpan.Zero, "Configuração 'Health:Outbox' inválida: SampleInterval precisa ser positivo.")
            .ValidateOnStart();
        services.AddHealthChecks()
            .Add(new HealthCheckRegistration(
                "postgres",
                provider => new PostgresHealthCheck(provider.GetRequiredService<NpgsqlDataSource>(), ManagementMigrations.Target.DisplayName),
                failureStatus: null,
                tags: [ReadinessTag]))
            .AddCheck<OutboxBacklogHealthCheck>("outbox-backlog");

        return services;
    }

    /// <summary>Conexão com o RabbitMQ, publisher com confirms, relay da Outbox como serviço hospedado e gauges da Outbox.</summary>
    public static IServiceCollection AddManagementMessaging(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<RabbitMqOptions>()
            .Validate(options => options.IsValid(), "Configuração 'RabbitMq' inválida: host, porta, usuário, vhost e tempos precisam ser positivos e coerentes.")
            .ValidateOnStart();
        services.AddOptions<OutboxRelayOptions>()
            .Validate(options => options.IsValid(), "Configuração 'Outbox:Relay' inválida: lote, lease, polling e pausas precisam ser positivos e coerentes.")
            .ValidateOnStart();

        services.TryAddSingleton<MessagingMetrics>();
        services.TryAddSingleton<RabbitMqConnection>();
        services.TryAddSingleton<OutboxSignal>();
        services.AddSingleton<OutboxRelayStatus>();
        services.TryAddSingleton<IOutboxStore, OutboxStore>();
        services.TryAddSingleton<OutboxBacklogSnapshot>();
        services.AddSingleton<OutboxMetrics>();
        services.AddHostedService<OutboxBacklogSampler>();
        services.AddSingleton<RabbitMqEventPublisher>();
        services.AddSingleton<IOutboxPublisher>(provider => provider.GetRequiredService<RabbitMqEventPublisher>());
        services.AddSingleton<OutboxRelay>();
        services.AddHostedService<OutboxRelayWorker>();

        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq");

        return services;
    }
}
