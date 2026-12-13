using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.Management.Api.Correlation;
using CashFlow.Management.Api.Endpoints;
using CashFlow.Management.Api.Errors;
using CashFlow.Management.Api.Health;
using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Calendar;
using CashFlow.Management.Application.DependencyInjection;
using CashFlow.Management.Infrastructure.DependencyInjection;
using CashFlow.Management.Infrastructure.Health;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.Management.Infrastructure.Persistence;
using Serilog;
using Serilog.Formatting.Compact;

// O mesmo binário serve de sonda de saúde para o HEALTHCHECK do Docker.
if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync();
}

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console(new CompactJsonFormatter())
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // preserveStaticLogger: o logger do host é próprio e descartado com ele. O estático fica como logger de bootstrap,
    // o que permite hospedar mais de uma instância da API no mesmo processo (testes de integração em paralelo).
    builder.Host.UseSerilog(
        (context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Service", "management-api")
            .WriteTo.Console(new CompactJsonFormatter()),
        preserveStaticLogger: true);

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

    builder.Services.AddScoped<CorrelationContext>();
    builder.Services.AddScoped<ICorrelationContext>(provider => provider.GetRequiredService<CorrelationContext>());

    // Com ThrowOnBadRequest, corpo ilegível vira exceção e o ApiExceptionHandler responde ProblemDetails com o campo.
    builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<ApiExceptionHandler>();
    builder.Services.AddOpenApi();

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
    app.MapHealthEndpoints();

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
