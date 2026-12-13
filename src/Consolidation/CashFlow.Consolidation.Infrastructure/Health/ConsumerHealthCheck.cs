using CashFlow.Consolidation.Infrastructure.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CashFlow.Consolidation.Infrastructure.Health;

/// <summary>
/// Estado do consumidor para <c>/health/ready</c>: pronto só enquanto consome. Em pausa ou sem broker o Worker está
/// vivo mas não consolida; o orquestrador deve tirá-lo do rodízio sem reiniciá-lo, porque a retomada é automática
/// quando a infraestrutura volta (proposta §4.3). Na subida, <c>Connecting</c> segura o <c>--wait</c> do Compose até
/// o primeiro <c>basic.consume</c>.
/// </summary>
public sealed class ConsumerHealthCheck(ConsumerStatus status) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>
        {
            ["state"] = status.State.ToString(),
            ["applied"] = status.Applied,
            ["duplicates"] = status.Duplicates,
            ["poison"] = status.Poison,
            ["requeued"] = status.Requeued,
            ["retries"] = status.Retries,
            ["pauses"] = status.Pauses,
            ["channelFailures"] = status.ChannelFailures,
        };
        if (status.LastError is { } lastError)
        {
            data["lastError"] = lastError;
        }

        var result = status.State switch
        {
            ConsumerState.Consuming => HealthCheckResult.Healthy("Consumindo a fila de lançamentos.", data),
            ConsumerState.Connecting => HealthCheckResult.Unhealthy("Sem consumo: aguardando conexão com o RabbitMQ.", data: data),
            ConsumerState.Stopped => HealthCheckResult.Unhealthy("Consumidor encerrado.", data: data),
            _ => Paused(data),
        };

        return Task.FromResult(result);
    }

    private HealthCheckResult Paused(Dictionary<string, object> data)
    {
        data["pauseReason"] = status.PauseReason ?? string.Empty;
        if (status.PausedSince is { } since)
        {
            data["pausedSince"] = since;
        }

        return HealthCheckResult.Unhealthy("Consumo pausado: infraestrutura indisponível; mensagens aguardam na fila.", data: data);
    }
}
