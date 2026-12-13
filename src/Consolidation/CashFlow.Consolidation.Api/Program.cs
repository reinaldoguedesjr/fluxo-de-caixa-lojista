using CashFlow.BuildingBlocks.Hosting.Correlation;
using CashFlow.BuildingBlocks.Hosting.DependencyInjection;
using CashFlow.BuildingBlocks.Hosting.Health;
using CashFlow.BuildingBlocks.Hosting.Logging;
using CashFlow.BuildingBlocks.Hosting.Observability;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Consolidation.Api.Endpoints;
using CashFlow.Consolidation.Application.DependencyInjection;
using CashFlow.Consolidation.Infrastructure.DependencyInjection;
using Serilog;

// O mesmo binário serve de sonda de saúde para o HEALTHCHECK do Docker.
if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync(defaultPort: 5200);
}

Log.Logger = CashFlowSerilog.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.UseCashFlowSerilog("consolidation-api");
    builder.AddCashFlowOpenTelemetry("consolidation-api");

    var connectionString = builder.Configuration.GetConnectionString("Consolidation")
        ?? throw new InvalidOperationException("A connection string 'Consolidation' não foi configurada (ConnectionStrings__Consolidation).");

    builder.Services.AddConsolidationApplication();
    builder.Services.AddConsolidationPersistence(connectionString);
    builder.Services.AddCashFlowApiDefaults();
    builder.Services.AddOpenApi();

    // Todo health check responde em até 2 s; estourado o prazo, reporta Unhealthy em vez de travar a sonda.
    builder.Services.AddCashFlowHealthCheckTimeout();

    var app = builder.Build();

    // A API de leitura também migra: no Compose, API e Worker sobem juntos e qualquer um pode chegar primeiro.
    // O advisory lock garante que só um aplica os scripts.
    app.Services.GetRequiredService<DatabaseMigrator>().Migrate();

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    app.MapOpenApi();
    if (app.Environment.IsDevelopment())
    {
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "Consolidation API v1");
            options.RoutePrefix = "swagger";
        });
    }

    app.MapDailyBalanceEndpoints();
    app.MapHealthEndpoints(ConsolidationInfrastructureServiceCollectionExtensions.ReadinessTag);

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    Log.Fatal(exception, "A Consolidation.Api encerrou por erro na inicialização.");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
