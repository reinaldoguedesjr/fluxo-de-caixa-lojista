using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.Management.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CashFlow.TestSupport.Hosting;

/// <summary>
/// Hospeda a Management.Api em processo contra o banco do escopo de isolamento. O <c>Program</c> real é executado,
/// com a mesma composição de dependências da produção; só a configuração muda. Sem broker informado, o relay da
/// Outbox fica desligado; com broker, roda com pausas curtas para os cenários de falha terminarem em segundos.
/// </summary>
public sealed class ManagementApiFactory(
    string managementConnectionString,
    RabbitMqOptions? rabbitMq = null,
    IReadOnlyDictionary<string, string?>? extraSettings = null) : WebApplicationFactory<AssemblyMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Management", managementConnectionString);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        if (rabbitMq is null)
        {
            builder.UseSetting("Outbox:Relay:Enabled", "false");
        }
        else
        {
            builder.UseSetting("RabbitMq:HostName", rabbitMq.HostName);
            builder.UseSetting("RabbitMq:Port", rabbitMq.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting("RabbitMq:UserName", rabbitMq.UserName);
            builder.UseSetting("RabbitMq:Password", rabbitMq.Password);
            builder.UseSetting("RabbitMq:ClientProvidedName", rabbitMq.ClientProvidedName);
            builder.UseSetting("RabbitMq:PublishTimeout", rabbitMq.PublishTimeout.ToString());
            builder.UseSetting("RabbitMq:ReconnectInitialDelay", rabbitMq.ReconnectInitialDelay.ToString());
            builder.UseSetting("RabbitMq:ReconnectMaxDelay", rabbitMq.ReconnectMaxDelay.ToString());
            builder.UseSetting("Outbox:Relay:Enabled", "true");
            builder.UseSetting("Outbox:Relay:PauseInitialDelay", "00:00:00.200");
            builder.UseSetting("Outbox:Relay:PauseMaxDelay", "00:00:02");
        }

        foreach (var (key, value) in extraSettings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }
    }
}
