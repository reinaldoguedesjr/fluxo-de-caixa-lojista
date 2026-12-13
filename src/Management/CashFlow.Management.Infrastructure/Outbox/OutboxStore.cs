using Dapper;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Implementação Dapper de <see cref="IOutboxStore"/>; cada operação é um comando curto, sem transação longa.</summary>
public sealed class OutboxStore(NpgsqlDataSource dataSource) : IOutboxStore
{
    /// <summary>Tamanho da coluna <c>last_error</c>; erros maiores são truncados.</summary>
    public const int MaxErrorLength = 1000;

    public async Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, TimeSpan lease, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(batchSize, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lease, TimeSpan.Zero);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<OutboxRow>(new CommandDefinition(
            OutboxSql.Claim,
            new { BatchSize = batchSize, Lease = lease },
            cancellationToken: cancellationToken));

        return rows.Select(row => row.ToMessage()).ToList();
    }

    public async Task MarkPublishedAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(OutboxSql.MarkPublished, new { Ids = ids.ToArray() }, cancellationToken: cancellationToken));
    }

    public async Task RecordFailureAsync(long id, string errorDescription, TimeSpan retryAfter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(errorDescription);

        var truncated = errorDescription.Length <= MaxErrorLength ? errorDescription : errorDescription[..MaxErrorLength];
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            OutboxSql.RecordFailure,
            new { Id = id, Error = truncated, RetryAfter = retryAfter },
            cancellationToken: cancellationToken));
    }

    public async Task ReleaseAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(OutboxSql.Release, new { Ids = ids.ToArray() }, cancellationToken: cancellationToken));
    }

    public async Task<OutboxBacklog> GetBacklogAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var (pending, oldestCreatedAt) = await connection.QuerySingleAsync<(long Pending, DateTime? OldestCreatedAt)>(
            new CommandDefinition(OutboxSql.Backlog, cancellationToken: cancellationToken));

        return new OutboxBacklog(
            pending,
            oldestCreatedAt.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(oldestCreatedAt.Value, DateTimeKind.Utc)) : null);
    }
}
