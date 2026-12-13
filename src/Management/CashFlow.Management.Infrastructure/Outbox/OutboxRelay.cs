using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Uma passada do relay (proposta §8.3, ADR-0014): reivindica um lote, publica com até <see cref="IOutboxPublisher.MaxConcurrentPublishes"/>
/// mensagens em voo e marca as confirmadas em um único comando. Mensagem não roteável é reagendada sozinha; falha do
/// broker interrompe o lote (as não tentadas voltam às pendentes) e pede pausa ao laço de hospedagem. Sem máximo de
/// tentativas: o evento tem que sair, e o atraso é exposto pelo health check. A ordem dentro do lote não é garantida;
/// a consolidação é soma por dia e não depende dela (ADR-0010).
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

        var outcomes = new PublishOutcome[batch.Count];
        var errors = new OutboxPublishException?[batch.Count];
        var interrupted = 0;
        var parallelism = Math.Clamp(publisher.MaxConcurrentPublishes, 1, batch.Count);
        await Parallel.ForEachAsync(
            Enumerable.Range(0, batch.Count),
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                if (Volatile.Read(ref interrupted) != 0)
                {
                    return;
                }

                try
                {
                    await publisher.PublishAsync(batch[index], token);
                    outcomes[index] = PublishOutcome.Published;
                }
                catch (OutboxPublishException exception) when (!exception.PausesRelay)
                {
                    outcomes[index] = PublishOutcome.Unroutable;
                    errors[index] = exception;
                }
                catch (OutboxPublishException exception)
                {
                    outcomes[index] = PublishOutcome.Interrupted;
                    errors[index] = exception;
                    Interlocked.Exchange(ref interrupted, 1);
                }
            });

        var published = Ids(batch, outcomes, PublishOutcome.Published);
        if (published.Count > 0)
        {
            await store.MarkPublishedAsync(published, cancellationToken);
        }

        var unroutable = 0;
        OutboxPublishException? pause = null;
        OutboxMessage? pausedAt = null;
        for (var index = 0; index < batch.Count; index++)
        {
            var message = batch[index];
            switch (outcomes[index])
            {
                case PublishOutcome.Unroutable:
                    var retryAfter = UnroutableRetryDelay(message.Attempts, settings.UnroutableRetryMaxDelay);
                    await store.RecordFailureAsync(message.Id, Describe(errors[index]!), retryAfter, cancellationToken);
                    unroutable++;
                    OutboxRelayLog.MessageUnroutable(logger, message.MessageId, message.MessageType, message.Attempts, retryAfter.TotalSeconds);
                    break;
                case PublishOutcome.Interrupted:
                    await store.RecordFailureAsync(message.Id, Describe(errors[index]!), TimeSpan.Zero, cancellationToken);
                    pause ??= errors[index];
                    pausedAt ??= message;
                    break;
            }
        }

        var released = Ids(batch, outcomes, PublishOutcome.NotAttempted);
        if (released.Count > 0)
        {
            await store.ReleaseAsync(released, cancellationToken);
        }

        if (pause is not null)
        {
            OutboxRelayLog.BatchInterrupted(logger, pause, pause.Kind.ToString(), pausedAt!.MessageId, published.Count, released.Count);
            return new OutboxRelayCycle(batch.Count, published.Count, unroutable, pause.Kind, Drain: false);
        }

        return new OutboxRelayCycle(batch.Count, published.Count, unroutable, null, Drain: batch.Count == settings.BatchSize);
    }

    /// <summary>Backoff por mensagem: 2 s, 4 s, 8 s, ... até o teto. Só para mensagem devolvida; o resto pausa o relay.</summary>
    internal static TimeSpan UnroutableRetryDelay(int attempts, TimeSpan maxDelay)
    {
        var exponent = Math.Clamp(attempts, 1, 20);
        var seconds = Math.Min(Math.Pow(2, exponent), maxDelay.TotalSeconds);
        return TimeSpan.FromSeconds(seconds);
    }

    private static List<long> Ids(IReadOnlyList<OutboxMessage> batch, PublishOutcome[] outcomes, PublishOutcome outcome)
    {
        var ids = new List<long>();
        for (var index = 0; index < batch.Count; index++)
        {
            if (outcomes[index] == outcome)
            {
                ids.Add(batch[index].Id);
            }
        }

        return ids;
    }

    private static string Describe(OutboxPublishException exception) =>
        exception.InnerException is null
            ? $"{exception.Kind}: {exception.Message}"
            : $"{exception.Kind}: {exception.Message} ({exception.InnerException.GetType().Name}: {exception.InnerException.Message})";
}
