using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Health;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Mede o backlog da Outbox em intervalos curtos para alimentar os gauges <c>cashflow.outbox.*</c>. Uma consulta leve
/// (índice parcial das pendentes) a cada poucos segundos; falha do banco só é registrada, porque a gestão não depende
/// disso para operar. Recebe <see cref="OutboxMetrics"/> para que os gauges existam desde a subida do processo.
/// </summary>
public sealed class OutboxBacklogSampler(
    IOutboxStore store,
    OutboxBacklogSnapshot snapshot,
    OutboxMetrics metrics,
    IOptions<OutboxBacklogOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxBacklogSampler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        var interval = options.Value.SampleInterval;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    snapshot.Update(await store.GetBacklogAsync(stoppingToken), timeProvider.GetUtcNow());
                }
                catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
                {
                    OutboxRelayLog.BacklogSampleFailed(logger, exception, interval.TotalSeconds);
                }

                await Task.Delay(interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Desligamento do host.
        }
    }
}
