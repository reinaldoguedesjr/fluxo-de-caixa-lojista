using CashFlow.Consolidation.Infrastructure.Diagnostics;
using CashFlow.Consolidation.Infrastructure.Messaging;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

/// <summary>O estado do consumidor sai como conjunto de medições: 1 só no estado atual.</summary>
public sealed class ConsolidationMetricsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Estado_atual_vale_um_e_os_demais_zero()
    {
        var status = new ConsumerStatus();
        using var metrics = new ConsolidationMetrics(status);
        using var state = new MetricCollector<int>(metrics, ConsolidationMetrics.MeterName, "cashflow.consolidation.consumer_state");
        using var paused = new MetricCollector<int>(metrics, ConsolidationMetrics.MeterName, "cashflow.consolidation.consumer_paused");

        status.SetState(ConsumerState.Pausing, "banco fora", Now);
        status.SetState(ConsumerState.Paused, null, Now);
        state.RecordObservableInstruments();
        paused.RecordObservableInstruments();

        var byState = state.GetMeasurementSnapshot().ToDictionary(m => (string)m.Tags["state"]!, m => m.Value);
        byState.Should().HaveCount(Enum.GetValues<ConsumerState>().Length);
        byState["Paused"].Should().Be(1);
        byState.Where(pair => pair.Key != "Paused").Should().OnlyContain(pair => pair.Value == 0);
        paused.LastMeasurement!.Value.Should().Be(1);

        status.SetState(ConsumerState.Consuming, null, Now);
        state.Clear();
        state.RecordObservableInstruments();
        paused.RecordObservableInstruments();

        state.GetMeasurementSnapshot().Single(m => Equals(m.Tags["state"], "Consuming")).Value.Should().Be(1);
        paused.LastMeasurement!.Value.Should().Be(0);
    }
}
