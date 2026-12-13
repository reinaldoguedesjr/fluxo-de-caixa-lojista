using System.Diagnostics.Metrics;
using CashFlow.Consolidation.Infrastructure.Messaging;

namespace CashFlow.Consolidation.Infrastructure.Diagnostics;

/// <summary>
/// Gauges do consumidor (SDD §11). O estado sai como conjunto: uma medição por estado possível, valendo 1 só no
/// estado atual, o que permite ao dashboard mostrar "em que estado está" sem mapear números; a quantidade de handlers
/// em voo completa o quadro. Lidos sob demanda a partir do <see cref="ConsumerStatus"/>.
/// </summary>
public sealed class ConsolidationMetrics : IDisposable
{
    public const string MeterName = "CashFlow.Consolidation";

    private static readonly ConsumerState[] States = Enum.GetValues<ConsumerState>();

    private readonly Meter _meter;

    public ConsolidationMetrics(ConsumerStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        // O próprio objeto é o escopo do medidor: em testes com vários hosts no mesmo processo, um coletor preso ao nome
        // pegaria o primeiro medidor publicado, não o deste host.
        _meter = new Meter(new MeterOptions(MeterName) { Scope = this });

        _meter.CreateObservableGauge(
            "cashflow.consolidation.consumer_state",
            () => States.Select(state => new Measurement<int>(status.State == state ? 1 : 0, new KeyValuePair<string, object?>("state", state.ToString()))),
            "{state}",
            "1 na medição cujo rótulo state é o estado atual do consumidor; 0 nas demais.");
        _meter.CreateObservableGauge(
            "cashflow.consolidation.consumer_paused",
            () => status.State is ConsumerState.Pausing or ConsumerState.Paused ? 1 : 0,
            "{state}",
            "1 enquanto o consumo está pausado por infraestrutura indisponível.");
    }

    public void Dispose() => _meter.Dispose();
}
