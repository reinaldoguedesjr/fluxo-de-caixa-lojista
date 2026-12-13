using System.Diagnostics.Metrics;
using CashFlow.Management.Infrastructure.Outbox;

namespace CashFlow.Management.Infrastructure.Diagnostics;

/// <summary>
/// Gauges da Outbox (SDD §11): pendentes, idade da mais antiga e se o relay está em pausa. Lidos sob demanda pelo
/// coletor a partir do retrato mantido pelo amostrador e do estado do relay; nenhuma consulta ao banco acontece aqui.
/// </summary>
public sealed class OutboxMetrics : IDisposable
{
    public const string MeterName = "CashFlow.Management";

    private readonly Meter _meter;

    public OutboxMetrics(OutboxBacklogSnapshot snapshot, OutboxRelayStatus relayStatus, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(relayStatus);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // O próprio objeto é o escopo do medidor (ver ManagementMetrics).
        _meter = new Meter(new MeterOptions(MeterName) { Scope = this });

        _meter.CreateObservableGauge("cashflow.outbox.pending", () => snapshot.Current.Pending, "{message}", "Mensagens da Outbox aguardando publicação, na última amostra.");
        _meter.CreateObservableGauge("cashflow.outbox.oldest_pending_age", () => snapshot.Current.OldestPendingSeconds(timeProvider.GetUtcNow()), "s", "Idade da mensagem pendente mais antiga, na última amostra.");
        _meter.CreateObservableGauge("cashflow.outbox.publisher_paused", () => relayStatus.IsPaused ? 1 : 0, "{state}", "1 enquanto o relay está em pausa por broker indisponível ou backpressure.");
    }

    public void Dispose() => _meter.Dispose();
}
