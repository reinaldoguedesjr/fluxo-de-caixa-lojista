using CashFlow.BuildingBlocks.Hosting.Health;
using CashFlow.BuildingBlocks.Hosting.Logging;
using CashFlow.BuildingBlocks.Hosting.Observability;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Consolidation.Application.DependencyInjection;
using CashFlow.Consolidation.Infrastructure.DependencyInjection;
using CashFlow.Consolidation.Infrastructure.Messaging;
using Serilog;

// O mesmo binário serve de sonda de saúde para o HEALTHCHECK do Docker.
if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync(defaultPort: 5300);
}

Log.Logger = CashFlowSerilog.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.UseCashFlowSerilog("consolidation-worker");
    builder.AddCashFlowOpenTelemetry("consolidation-worker");

    var connectionString = builder.Configuration.GetConnectionString("Consolidation")
        ?? throw new InvalidOperationException("A connection string 'Consolidation' não foi configurada (ConnectionStrings__Consolidation).");

    builder.Services.AddConsolidationApplication();
    builder.Services.AddConsolidationPersistence(connectionString);
    builder.Services.AddConsolidationMessaging();
    builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
    builder.Services.Configure<ConsumerOptions>(builder.Configuration.GetSection(ConsumerOptions.SectionName));

    // O consumidor drena os handlers em voo por até 10 s; o host precisa esperar mais que isso antes de abortar.
    builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(15));

    // Todo health check responde em até 2 s; estourado o prazo, reporta Unhealthy em vez de travar a sonda.
    builder.Services.AddCashFlowHealthCheckTimeout();

    var app = builder.Build();

    // Migrações antes de consumir: o consumidor nunca deve devolver mensagens à fila por falta de tabela.
    app.Services.GetRequiredService<DatabaseMigrator>().Migrate();

    app.MapHealthEndpoints(ConsolidationInfrastructureServiceCollectionExtensions.ReadinessTag);

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    Log.Fatal(exception, "O Consolidation.Worker encerrou por erro na inicialização.");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
