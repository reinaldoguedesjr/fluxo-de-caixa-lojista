using System.Diagnostics;
using CashFlow.BuildingBlocks.Hosting.Health;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CashFlow.UnitTests.BuildingBlocks;

/// <summary>Um check que não responde não pode segurar a sonda: estourado o prazo, vira Unhealthy e os demais seguem.</summary>
public sealed class HealthCheckTimeoutExtensionsTests
{
    [Fact]
    public async Task Check_lento_reporta_unhealthy_no_prazo_e_nao_atrasa_os_demais()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddAsyncCheck("lento", async cancellationToken =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                return HealthCheckResult.Healthy();
            })
            .AddCheck("rapido", () => HealthCheckResult.Healthy("ok"));
        services.AddCashFlowHealthCheckTimeout(TimeSpan.FromMilliseconds(300));
        await using var provider = services.BuildServiceProvider();

        var stopwatch = Stopwatch.StartNew();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);
        stopwatch.Stop();

        report.Status.Should().Be(HealthStatus.Unhealthy);
        report.Entries["lento"].Status.Should().Be(HealthStatus.Unhealthy);
        report.Entries["rapido"].Status.Should().Be(HealthStatus.Healthy);
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "o prazo de 300 ms tem que valer, não os 30 s do check");
    }

    [Fact]
    public void Prazo_proprio_de_um_check_e_preservado()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHealthChecks()
            .AddCheck("com-prazo", () => HealthCheckResult.Healthy(), timeout: TimeSpan.FromSeconds(9))
            .AddCheck("sem-prazo", () => HealthCheckResult.Healthy());
        services.AddCashFlowHealthCheckTimeout();
        using var provider = services.BuildServiceProvider();

        var registrations = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value.Registrations.ToDictionary(r => r.Name);

        registrations["com-prazo"].Timeout.Should().Be(TimeSpan.FromSeconds(9));
        registrations["sem-prazo"].Timeout.Should().Be(HealthCheckTimeoutExtensions.DefaultTimeout);
    }

    [Fact]
    public void Prazo_nao_positivo_e_recusado()
    {
        var act = () => new ServiceCollection().AddCashFlowHealthCheckTimeout(TimeSpan.Zero);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
