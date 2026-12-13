using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Domain.Entries;
using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.Management.Infrastructure.Persistence;
using CashFlow.TestSupport.Postgres;
using Dapper;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Popula a Outbox pelo caminho real: lançamento e evento gravados juntos pelo repositório.</summary>
internal static class OutboxSeed
{
    private static readonly DateOnly Today = new(2026, 12, 12);

    public static async Task<IReadOnlyList<Guid>> InsertAsync(IsolationScope scope, int count, CancellationToken cancellationToken)
    {
        var repository = new EntryRepository(scope.ManagementDataSource, new OutboxSignal(), new ManagementMetrics());
        var eventIds = new List<Guid>(count);
        var now = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            var createdAt = now.AddMilliseconds(i);
            var entry = Entry.Record(i % 2 == 0 ? EntryType.Credit : EntryType.Debit, 10m + i, Today, $"lançamento {i}", Today, createdAt);
            var integrationEvent = new EntryRecordedV1(Guid.CreateVersion7(createdAt), entry.Id, entry.Type.ToString(), entry.Amount, entry.Date, entry.CreatedAt);
            await repository.AddAsync(entry, integrationEvent, $"corr-{i}", cancellationToken);
            eventIds.Add(integrationEvent.EventId);
        }

        return eventIds;
    }

    public static async Task<OutboxCounts> CountAsync(IsolationScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await scope.ManagementDataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<OutboxCounts>("""
            SELECT count(*) FILTER (WHERE published_at IS NOT NULL) AS Published,
                   count(*) FILTER (WHERE published_at IS NULL)     AS Pending,
                   count(*) FILTER (WHERE last_error IS NOT NULL)   AS WithError,
                   coalesce(max(attempts), 0)                        AS MaxAttempts
              FROM management.outbox_messages;
            """);
    }
}
