using CashFlow.Consolidation.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CashFlow.TestSupport.Hosting;

/// <summary>
/// Hospeda a Consolidation.Api em processo contra o banco de consolidação do escopo de isolamento. O <c>Program</c>
/// real é executado, com a mesma composição de dependências da produção; só a configuração muda.
/// </summary>
public sealed class ConsolidationApiFactory(string consolidationConnectionString) : WebApplicationFactory<AssemblyMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Consolidation", consolidationConnectionString);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
    }
}
