using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Uma passada do relay (proposta §8.3): reivindica um lote, publica em ordem e marca cada confirmação. Mensagem não
/// roteável é reagendada sozinha; falha do broker interrompe o lote, devolve as linhas não tentadas e pede pausa ao
/// laço de hospedagem. Sem máximo de tentativas: o evento tem que sair, e o atraso é exposto pelo health check.
/// </summary>
public sealed class OutboxRelay(
    IOutboxStore store,
    IOutboxPublisher publisher,
    IOptions<OutboxRelayOptions> options,
    ILogger<OutboxRelay> logger)
{
    public async Task<OutboxRelayCycle> RunCycleAsync(CancellationToken cancellationToken)
    {
        if (publisher.IsBlocked)
        {
            return new OutboxRelayCycle(0, 0, 0, PublishFailureKind.Blocked, Drain: false);
        }

        var settings = options.Value;
        var batch = await store.ClaimAsync(settings.BatchSize, settings.LeaseDuration, cancellationToken);
        if (batch.Count == 0)
        {
            return OutboxRelayCycle.Idle;
        }

        var published = 0;
        var unroutable = 0;
        for (var index = 0; index < batch.Count; index++)
        {
            var message = batch[index];
            try
            {
                await publisher.PublishAsync(message, cancellationToken);
                await store.MarkPublishedAsync(message.Id, cancellationToken);
                published++;
            }
            catch (OutboxPublishException exception) when (!exception.PausesRelay)
            {
                var retryAfter = UnroutableRetryDelay(message.Attempts, settings.UnroutableRetryMaxDelay);
                await store.RecordFailureAsync(message.Id, Describe(exception), retryAfter, cancellationToken);
                unroutable++;
                OutboxRelayLog.MessageUnroutable(logger, message.MessageId, message.MessageType, message.Attempts, retryAfter.TotalSeconds);
            }
            catch (OutboxPublishException exception)
            {
                await store.RecordFailureAsync(message.Id, Describe(exception), TimeSpan.Zero, cancellationToken);
                var remaining = batch.Skip(index + 1).Select(pending => pending.Id).ToList();
                await store.ReleaseAsync(remaining, cancellationToken);
                OutboxRelayLog.BatchInterrupted(logger, exception, exception.Kind.ToString(), message.MessageId, published, remaining.Count);
                return new OutboxRelayCycle(batch.Count, published, unroutable, exception.Kind, Drain: false);
            }
        }

        return new OutboxRelayCycle(batch.Count, published, unroutable, null, Drain: batch.Count == settings.BatchSize);
    }

    /// <summary>Backoff por mensagem: 2 s, 4 s, 8 s, ... até o teto. Só para mensagem devolvida; o resto pausa o relay.</summary>
    internal static TimeSpan UnroutableRetryDelay(int attempts, TimeSpan maxDelay)
    {
        var exponent = Math.Clamp(attempts, 1, 20);
        var seconds = Math.Min(Math.Pow(2, exponent), maxDelay.TotalSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    private static string Describe(OutboxPublishException exception) =>
        exception.InnerException is null
            ? $"{exception.Kind}: {exception.Message}"
            : $"{exception.Kind}: {exception.Message} ({exception.InnerException.GetType().Name}: {exception.InnerException.Message})";
}
