using System.Diagnostics.Metrics;

namespace CashFlow.Management.Infrastructure.Diagnostics;

/// <summary>Métricas de negócio da gestão. A exportação é do host; aqui só se registra o que aconteceu.</summary>
public sealed class ManagementMetrics : IDisposable
{
    public const string MeterName = "CashFlow.Management";

    private readonly Meter _meter;
    private readonly Counter<long> _entriesRecorded;

    public ManagementMetrics()
    {
    // O próprio objeto é o escopo do medidor: em testes com vários hosts no mesmo processo, um coletor preso ao nome
    // pegaria o primeiro medidor publicado, não o deste host.
        _meter = new Meter(new MeterOptions(MeterName) { Scope = this });
        _entriesRecorded = _meter.CreateCounter<long>("cashflow.management.entries_recorded", "{entry}", "Lançamentos gravados, por tipo (Credit ou Debit).");
    }

    public void EntryRecorded(string type) => _entriesRecorded.Add(1, new KeyValuePair<string, object?>("type", type));

    public void Dispose() => _meter.Dispose();
}
