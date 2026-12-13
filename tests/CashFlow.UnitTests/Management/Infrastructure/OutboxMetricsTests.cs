using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Time.Testing;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Os gauges da Outbox refletem o último retrato e o estado do relay, sem tocar o banco.</summary>
public sealed class OutboxMetricsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Gauges_refletem_pendentes_idade_e_pausa()
    {
        var time = new FakeTimeProvider(Now);
        var snapshot = new OutboxBacklogSnapshot();
        var status = new OutboxRelayStatus();
        using var metrics = new OutboxMetrics(snapshot, status, time);
        using var pending = new MetricCollector<long>(metrics, OutboxMetrics.MeterName, "cashflow.outbox.pending");
        using var age = new MetricCollector<double>(metrics, OutboxMetrics.MeterName, "cashflow.outbox.oldest_pending_age");
        using var paused = new MetricCollector<int>(metrics, OutboxMetrics.MeterName, "cashflow.outbox.publisher_paused");

        pending.RecordObservableInstruments();
        age.RecordObservableInstruments();
        paused.RecordObservableInstruments();
        pending.LastMeasurement!.Value.Should().Be(0);
        age.LastMeasurement!.Value.Should().Be(0);
        paused.LastMeasurement!.Value.Should().Be(0);

        snapshot.Update(new OutboxBacklog(5, Now.AddSeconds(-30)), Now);
        status.EnterPause("broker fora", Now.AddSeconds(10));
        time.Advance(TimeSpan.FromSeconds(15));
        pending.RecordObservableInstruments();
        age.RecordObservableInstruments();
        paused.RecordObservableInstruments();

        pending.LastMeasurement!.Value.Should().Be(5);
        age.LastMeasurement!.Value.Should().BeApproximately(45, 0.01, "30 s na amostra mais 15 s decorridos");
        paused.LastMeasurement!.Value.Should().Be(1);
        snapshot.SampledAt.Should().Be(Now);
    }

    [Fact]
    public void Backlog_vazio_tem_idade_zero_e_idade_nunca_e_negativa()
    {
        OutboxBacklog.Empty.OldestPendingSeconds(Now).Should().Be(0);
        new OutboxBacklog(1, Now.AddSeconds(5)).OldestPendingSeconds(Now).Should().Be(0, "relógio do banco à frente não vira idade negativa");
        new OutboxBacklog(1, Now.AddSeconds(-90)).OldestPendingSeconds(Now).Should().Be(90);
    }
}
