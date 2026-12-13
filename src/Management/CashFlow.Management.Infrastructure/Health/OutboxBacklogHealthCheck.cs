using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Health;

/// <summary>
/// Expõe o atraso da publicação: quantas mensagens aguardam e há quanto tempo a mais antiga espera. Nunca reporta
/// Unhealthy: backlog é degradação, não indisponibilidade; a gestão continua aceitando lançamentos. Cada leitura
/// também atualiza o retrato que alimenta os gauges.
/// </summary>
public sealed class OutboxBacklogHealthCheck(
    IOutboxStore store,
    OutboxBacklogSnapshot snapshot,
    IOptions<OutboxBacklogOptions> options,
    TimeProvider timeProvider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            var backlog = await store.GetBacklogAsync(cancellationToken);
            snapshot.Update(backlog, now);

            var oldestPendingSeconds = backlog.OldestPendingSeconds(now);
            var data = new Dictionary<string, object>
            {
                ["pendingMessages"] = backlog.Pending,
                ["oldestPendingSeconds"] = Math.Round(oldestPendingSeconds, 1),
            };

            var limits = options.Value;
            var degraded = backlog.Pending > limits.DegradedAfterPendingMessages || oldestPendingSeconds > limits.DegradedAfterOldestPendingSeconds;

            return degraded
                ? HealthCheckResult.Degraded("Outbox com atraso de publicação.", data: data)
                : HealthCheckResult.Healthy("Outbox em dia.", data);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return HealthCheckResult.Degraded("Não foi possível consultar a Outbox.", exception);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Degraded("A consulta à Outbox não respondeu no prazo.", exception);
        }
    }
}
