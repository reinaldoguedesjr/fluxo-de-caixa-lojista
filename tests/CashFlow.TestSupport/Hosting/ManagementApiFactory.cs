using CashFlow.Management.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CashFlow.TestSupport.Hosting;

/// <summary>
/// Hospeda a Management.Api em processo contra o banco do escopo de isolamento. O <c>Program</c> real é executado,
/// com a mesma composição de dependências da produção; só a configuração muda.
/// </summary>
public sealed class ManagementApiFactory(string managementConnectionString) : WebApplicationFactory<AssemblyMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Management", managementConnectionString);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
    }
}
