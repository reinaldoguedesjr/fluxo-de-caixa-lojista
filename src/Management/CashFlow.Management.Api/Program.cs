using CashFlow.BuildingBlocks.Hosting.Correlation;
using CashFlow.BuildingBlocks.Hosting.DependencyInjection;
using CashFlow.BuildingBlocks.Hosting.Health;
using CashFlow.BuildingBlocks.Hosting.Logging;
using CashFlow.BuildingBlocks.Hosting.Observability;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Management.Api.Correlation;
using CashFlow.Management.Api.Endpoints;
using CashFlow.Management.Api.Errors;
using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Calendar;
using CashFlow.Management.Application.DependencyInjection;
using CashFlow.Management.Infrastructure.DependencyInjection;
using CashFlow.Management.Infrastructure.Health;
using CashFlow.Management.Infrastructure.Outbox;
using Serilog;

// O mesmo binário serve de sonda de saúde para o HEALTHCHECK do Docker.
if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync(defaultPort: 5100);
}

Log.Logger = CashFlowSerilog.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.UseCashFlowSerilog("management-api");
    builder.AddCashFlowOpenTelemetry("management-api");

    var connectionString = builder.Configuration.GetConnectionString("Management")
        ?? throw new InvalidOperationException("A connection string 'Management' não foi configurada (ConnectionStrings__Management).");

    builder.Services.AddManagementApplication();
    builder.Services.Configure<BusinessCalendarOptions>(builder.Configuration.GetSection(BusinessCalendarOptions.SectionName));
    builder.Services.AddManagementPersistence(connectionString);
    builder.Services.Configure<OutboxBacklogOptions>(builder.Configuration.GetSection(OutboxBacklogOptions.SectionName));

    // Relay da Outbox e publisher: hospedados aqui, mas a API não depende deles para responder (RNF-1).
    builder.Services.AddManagementMessaging();
    builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
    builder.Services.Configure<OutboxRelayOptions>(builder.Configuration.GetSection(OutboxRelayOptions.SectionName));

    // O handler de domínio vem antes do genérico: os handlers de exceção rodam na ordem de registro.
    builder.Services.AddExceptionHandler<DomainExceptionHandler>();
    builder.Services.AddCashFlowApiDefaults();
    builder.Services.AddScoped<ICorrelationContext, CorrelationContextAdapter>();
    builder.Services.AddOpenApi();

    // Todo health check responde em até 2 s; estourado o prazo, reporta Unhealthy em vez de travar a sonda.
    builder.Services.AddCashFlowHealthCheckTimeout();

    var app = builder.Build();

    // Migrações antes de aceitar tráfego: a API não deve responder 500 por falta de tabela.
    app.Services.GetRequiredService<DatabaseMigrator>().Migrate();

    // Correlação e log de requisição ficam por fora do tratamento de erros, para registrar o status final (400, 500)
    // e não a exceção em trânsito, e para que toda linha de log da requisição carregue o CorrelationId.
    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();
    app.UseStatusCodePages();

    app.MapOpenApi();
    if (app.Environment.IsDevelopment())
    {
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "Management API v1");
            options.RoutePrefix = "swagger";
        });
    }

    app.MapEntryEndpoints();
    app.MapHealthEndpoints(ManagementInfrastructureServiceCollectionExtensions.ReadinessTag);

    await app.RunAsync();
    return 0;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    Log.Fatal(exception, "A Management.Api encerrou por erro na inicialização.");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
