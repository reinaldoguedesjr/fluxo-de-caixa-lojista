using CashFlow.Management.Infrastructure.Diagnostics;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace CashFlow.UnitTests.Management.Infrastructure;

public sealed class ManagementMetricsTests
{
    [Fact]
    public void Lancamentos_gravados_sao_contados_por_tipo()
    {
        using var metrics = new ManagementMetrics();
        using var collector = new MetricCollector<long>(metrics, ManagementMetrics.MeterName, "cashflow.management.entries_recorded");

        metrics.EntryRecorded("Credit");
        metrics.EntryRecorded("Credit");
        metrics.EntryRecorded("Debit");

        var measurements = collector.GetMeasurementSnapshot();
        measurements.Where(m => Equals(m.Tags["type"], "Credit")).Sum(m => m.Value).Should().Be(2);
        measurements.Where(m => Equals(m.Tags["type"], "Debit")).Sum(m => m.Value).Should().Be(1);
    }
}
