using CashFlow.Management.Infrastructure.Health;
using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Backlog degrada, nunca derruba; e cada leitura atualiza o retrato que alimenta os gauges.</summary>
public sealed class OutboxBacklogHealthCheckTests
{
    private readonly FakeOutboxStore _store = new();
    private readonly OutboxBacklogSnapshot _snapshot = new();
    private readonly FakeTimeProvider _time;

    public OutboxBacklogHealthCheckTests()
    {
        _time = new FakeTimeProvider(_store.Now.AddSeconds(10));
    }

    [Fact]
    public async Task Dentro_dos_limites_e_healthy_com_os_dados_do_atraso()
    {
        _store.Add();
        _store.Add();
        var check = Create(new OutboxBacklogOptions());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["pendingMessages"].Should().Be(2L);
        result.Data["oldestPendingSeconds"].Should().Be(10d);
        _snapshot.Current.Pending.Should().Be(2);
        _snapshot.SampledAt.Should().Be(_time.GetUtcNow());
    }

    [Fact]
    public async Task Acima_de_um_limite_e_degraded()
    {
        _store.Add();
        var check = Create(new OutboxBacklogOptions { DegradedAfterOldestPendingSeconds = 5 });

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.Should().Be(HealthStatus.Degraded);
    }

    [Fact]
    public async Task Sem_pendentes_e_healthy_com_idade_zero()
    {
        var check = Create(new OutboxBacklogOptions());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["pendingMessages"].Should().Be(0L);
        result.Data["oldestPendingSeconds"].Should().Be(0d);
    }

    private OutboxBacklogHealthCheck Create(OutboxBacklogOptions options) => new(_store, _snapshot, Options.Create(options), _time);
}
