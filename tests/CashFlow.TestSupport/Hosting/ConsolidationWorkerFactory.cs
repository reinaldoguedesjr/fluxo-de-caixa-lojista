using System.Globalization;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.Consolidation.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CashFlow.TestSupport.Hosting;

/// <summary>
/// Hospeda o Consolidation.Worker em processo contra o banco de consolidação do escopo e um broker real. O
/// <c>Program</c> real é executado, com a mesma composição de dependências da produção; só a configuração muda. As
/// pausas são curtas para que os cenários de falha terminem em segundos. O host, e com ele o consumidor, só sobe na
/// primeira chamada a <c>CreateClient()</c> ou <c>Services</c>: <see cref="StartAsync"/> faz isso de forma explícita.
/// </summary>
public sealed class ConsolidationWorkerFactory(
    string consolidationConnectionString,
    RabbitMqOptions rabbitMq,
    IReadOnlyDictionary<string, string?>? extraSettings = null,
    Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<AssemblyMarker>
{
    /// <summary>Sobe o host e devolve um cliente HTTP para os endpoints de saúde.</summary>
    public HttpClient StartAsync() => CreateClient();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Consolidation", consolidationConnectionString);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.UseSetting("RabbitMq:HostName", rabbitMq.HostName);
        builder.UseSetting("RabbitMq:Port", rabbitMq.Port.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMq:UserName", rabbitMq.UserName);
        builder.UseSetting("RabbitMq:Password", rabbitMq.Password);
        builder.UseSetting("RabbitMq:ClientProvidedName", rabbitMq.ClientProvidedName);
        builder.UseSetting("RabbitMq:ReconnectInitialDelay", rabbitMq.ReconnectInitialDelay.ToString());
        builder.UseSetting("RabbitMq:ReconnectMaxDelay", rabbitMq.ReconnectMaxDelay.ToString());

        builder.UseSetting("Consumer:PauseInitialDelay", "00:00:00.200");
        builder.UseSetting("Consumer:PauseMaxDelay", "00:00:02");
        builder.UseSetting("Consumer:RetryDelays:0", "00:00:00.050");
        builder.UseSetting("Consumer:RetryDelays:1", "00:00:00.100");
        builder.UseSetting("Consumer:RetryDelays:2", "00:00:00.200");

        foreach (var (key, value) in extraSettings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}
