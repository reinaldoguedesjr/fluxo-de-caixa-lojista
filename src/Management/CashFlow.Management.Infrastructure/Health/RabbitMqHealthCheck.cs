using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CashFlow.Management.Infrastructure.Health;

/// <summary>
/// Estado do broker visto pela gestão. Nunca Unhealthy e fora do <c>ready</c>: broker fora do ar degrada a publicação,
/// não a gestão (RNF-1). A verificação tenta conectar, respeitando a janela de backoff da conexão.
/// </summary>
public sealed class RabbitMqHealthCheck(RabbitMqConnection connection, OutboxRelayStatus relayStatus) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>
        {
            ["relayPaused"] = relayStatus.IsPaused,
            ["relayPauseReason"] = relayStatus.PauseReason ?? string.Empty,
            ["relayTotalPublished"] = relayStatus.TotalPublished,
        };

        try
        {
            await connection.GetAsync(cancellationToken);
        }
        catch (BrokerUnavailableException exception)
        {
            data["retryAt"] = exception.RetryAt;
            return HealthCheckResult.Degraded("RabbitMQ inacessível; eventos aguardam na Outbox.", exception, data);
        }

        if (connection.IsBlocked)
        {
            data["blockedReason"] = connection.BlockedReason!;
            return HealthCheckResult.Degraded("RabbitMQ bloqueou a conexão por alarme de recursos.", data: data);
        }

        return relayStatus.IsPaused
            ? HealthCheckResult.Degraded("RabbitMQ acessível; relay em pausa após falha recente.", data: data)
            : HealthCheckResult.Healthy("RabbitMQ acessível.", data);
    }
}
