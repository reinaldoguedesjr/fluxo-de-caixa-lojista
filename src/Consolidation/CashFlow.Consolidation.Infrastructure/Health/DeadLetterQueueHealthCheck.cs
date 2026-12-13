using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client.Exceptions;

namespace CashFlow.Consolidation.Infrastructure.Health;

/// <summary>
/// Mensagens na DLQ pedem atenção humana (proposta §5.3), mas não tiram o Worker do rodízio: fora do <c>ready</c>,
/// nunca Unhealthy. Broker inacessível também só degrada; quem decide a prontidão é o estado do consumidor.
/// </summary>
public sealed class DeadLetterQueueHealthCheck(RabbitMqConnection connection) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object> { ["queue"] = CashFlowTopology.EntryRecordedDeadLetterQueue };
        try
        {
            var open = await connection.GetAsync(cancellationToken);
            await using var channel = await open.CreateChannelAsync(cancellationToken: cancellationToken);
            var count = await channel.MessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken);
            data["messages"] = count;
            return count == 0
                ? HealthCheckResult.Healthy("DLQ vazia.", data)
                : HealthCheckResult.Degraded("Há mensagens na DLQ aguardando análise.", data: data);
        }
        catch (BrokerUnavailableException exception)
        {
            data["retryAt"] = exception.RetryAt;
            return HealthCheckResult.Degraded("RabbitMQ inacessível; a DLQ não pôde ser inspecionada.", exception, data);
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or TimeoutException)
        {
            return HealthCheckResult.Degraded("Falha ao consultar a DLQ no RabbitMQ.", exception, data);
        }
    }
}
