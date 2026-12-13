using CashFlow.Management.Infrastructure.Outbox;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Outbox em memória com a mesma semântica do SQL: claim incrementa tentativas e aplica lease; release devolve a tentativa.</summary>
internal sealed class FakeOutboxStore : IOutboxStore
{
    private readonly List<Row> _rows = [];
    private long _nextId = 1;

    public IReadOnlyList<Row> Rows => _rows;

    public List<string> Calls { get; } = [];

    public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    public Row Add(string messageType = "entry.recorded.v1", string? correlationId = "corr")
    {
        var row = new Row(_nextId++, Guid.CreateVersion7(), messageType, """{"eventId":"x"}""", correlationId, Now);
        _rows.Add(row);
        return row;
    }

    public Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, TimeSpan lease, CancellationToken cancellationToken)
    {
        Calls.Add($"claim({batchSize})");
        var claimed = _rows
            .Where(row => row.PublishedAt is null && (row.LockedUntil is null || row.LockedUntil <= Now))
            .OrderBy(row => row.Id)
            .Take(batchSize)
            .ToList();

        foreach (var row in claimed)
        {
            row.Attempts++;
            row.LockedUntil = Now + lease;
        }

        IReadOnlyList<OutboxMessage> messages = claimed
            .Select(row => new OutboxMessage(row.Id, row.MessageId, row.MessageType, row.Payload, row.CorrelationId, row.OccurredAt, row.Attempts))
            .ToList();
        return Task.FromResult(messages);
    }

    public Task MarkPublishedAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        Calls.Add($"published({string.Join(',', ids)})");
        foreach (var id in ids)
        {
            var row = Find(id);
            row.PublishedAt = Now;
            row.LockedUntil = null;
            row.LastError = null;
        }

        return Task.CompletedTask;
    }

    public Task RecordFailureAsync(long id, string errorDescription, TimeSpan retryAfter, CancellationToken cancellationToken)
    {
        Calls.Add($"failed({id})");
        var row = Find(id);
        row.LastError = errorDescription;
        row.LockedUntil = Now + retryAfter;
        return Task.CompletedTask;
    }

    public Task ReleaseAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        Calls.Add($"released({string.Join(',', ids)})");
        foreach (var id in ids)
        {
            var row = Find(id);
            row.LockedUntil = null;
            row.Attempts--;
        }

        return Task.CompletedTask;
    }

    public Task<OutboxBacklog> GetBacklogAsync(CancellationToken cancellationToken)
    {
        Calls.Add("backlog");
        var pending = _rows.Where(row => row.PublishedAt is null).ToList();
        return Task.FromResult(new OutboxBacklog(pending.Count, pending.Count == 0 ? null : pending.Min(row => row.OccurredAt)));
    }

    private Row Find(long id) => _rows.Single(row => row.Id == id);

    internal sealed class Row(long id, Guid messageId, string messageType, string payload, string? correlationId, DateTimeOffset occurredAt)
    {
        public long Id { get; } = id;

        public Guid MessageId { get; } = messageId;

        public string MessageType { get; } = messageType;

        public string Payload { get; } = payload;

        public string? CorrelationId { get; } = correlationId;

        public DateTimeOffset OccurredAt { get; } = occurredAt;

        public int Attempts { get; set; }

        public DateTimeOffset? LockedUntil { get; set; }

        public DateTimeOffset? PublishedAt { get; set; }

        public string? LastError { get; set; }
    }
}
