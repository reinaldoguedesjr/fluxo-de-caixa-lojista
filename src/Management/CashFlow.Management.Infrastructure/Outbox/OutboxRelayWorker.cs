using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Laço de hospedagem do relay: passada atrás de passada enquanto houver lote cheio (drenagem); senão espera o sinal
/// de commit ou o polling. Falha do broker vira pausa adaptativa (1 s a 30 s com jitter), distinta do backoff por
/// mensagem (N6). Nenhuma falha derruba o laço: a gestão continua aceitando lançamentos com o broker fora (RNF-1).
/// </summary>
public sealed class OutboxRelayWorker(
    OutboxRelay relay,
    OutboxSignal signal,
    OutboxRelayStatus status,
    IOptions<OutboxRelayOptions> options,
    MessagingMetrics metrics,
    TimeProvider timeProvider,
    ILogger<OutboxRelayWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            OutboxRelayLog.Disabled(logger);
            return;
        }

        OutboxRelayLog.Started(logger, settings.BatchSize, settings.LeaseDuration.TotalSeconds, settings.PollingInterval.TotalMilliseconds);
        var pause = new Backoff(settings.PauseInitialDelay, settings.PauseMaxDelay);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                OutboxRelayCycle cycle;
                try
                {
                    cycle = await relay.RunCycleAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // Banco da gestão fora ou erro de programação: registra e tenta de novo; o laço não pode morrer.
                    var retryDelay = pause.Next();
                    OutboxRelayLog.CycleFailed(logger, exception, retryDelay.TotalSeconds);
                    status.EnterPause("falha na passada do relay", timeProvider.GetUtcNow() + retryDelay);
                    await Task.Delay(retryDelay, timeProvider, stoppingToken);
                    continue;
                }

                status.RecordCycle(cycle, timeProvider.GetUtcNow());

                if (cycle.Paused)
                {
                    var delay = pause.Next();
                    var reason = cycle.PauseReason!.Value.ToString();
                    metrics.PublisherPaused(reason);
                    status.EnterPause(reason, timeProvider.GetUtcNow() + delay);
                    OutboxRelayLog.Paused(logger, reason, delay.TotalSeconds, pause.Failures);
                    await Task.Delay(delay, timeProvider, stoppingToken);
                    continue;
                }

                if (status.IsPaused)
                {
                    status.LeavePause();
                    OutboxRelayLog.Resumed(logger, cycle.Published);
                }

                pause.Reset();

                if (cycle.Drain)
                {
                    continue;
                }

                await signal.WaitAsync(settings.PollingInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Desligamento do host.
        }
        finally
        {
            OutboxRelayLog.Stopped(logger);
        }
    }
}
