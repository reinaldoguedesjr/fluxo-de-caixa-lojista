using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Domain.Entries;
using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Outbox;
using Dapper;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Persistence;

/// <summary>
/// Persistência de lançamentos com Dapper. <see cref="AddAsync"/> grava o lançamento e o evento na Outbox dentro da
/// mesma transação: ou os dois existem, ou nenhum (ADR-0004). O <c>traceparent</c> da requisição vai junto, para o span
/// de publicação e o de consumo caírem no mesmo trace (ADR-0013). Depois do commit, acorda o relay deste processo.
/// </summary>
public sealed class EntryRepository(NpgsqlDataSource dataSource, OutboxSignal outboxSignal, ManagementMetrics metrics) : IEntryRepository
{
    public async Task AddAsync(Entry entry, EntryRecordedV1 integrationEvent, string? correlationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(integrationEvent);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(new CommandDefinition(
            EntrySql.Insert,
            new
            {
                entry.Id,
                Type = entry.Type.ToString(),
                entry.Amount,
                entry.Date,
                entry.Description,
                entry.CreatedAt,
            },
            transaction,
            cancellationToken: cancellationToken));

        await connection.ExecuteAsync(new CommandDefinition(
            EntrySql.InsertOutbox,
            new
            {
                MessageId = integrationEvent.EventId,
                MessageType = EntryRecordedV1.MessageType,
                Payload = JsonSerializer.Serialize(integrationEvent, EventSerializerOptions.Default),
                CorrelationId = correlationId,
                integrationEvent.OccurredAt,
                TraceParent = Activity.Current?.Id,
            },
            transaction,
            cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        metrics.EntryRecorded(entry.Type.ToString());
        outboxSignal.Notify();
    }

    public async Task<Entry?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<EntryRow>(new CommandDefinition(
            EntrySql.SelectById,
            new { Id = id },
            cancellationToken: cancellationToken));

        return row is null ? null : ToEntry(row);
    }

    public async Task<EntryPage> SearchAsync(EntrySearchCriteria criteria, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var where = BuildWhere(criteria);
        var parameters = new DynamicParameters();
        parameters.Add("From", criteria.From);
        parameters.Add("To", criteria.To);
        parameters.Add("Type", criteria.Type?.ToString());
        parameters.Add("PageSize", criteria.PageSize);
        parameters.Add("Offset", criteria.Offset);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var grid = await connection.QueryMultipleAsync(new CommandDefinition(
            EntrySql.SelectColumns + where + EntrySql.OrderAndPage + EntrySql.CountPrefix + where + ";",
            parameters,
            cancellationToken: cancellationToken));

        var rows = await grid.ReadAsync<EntryRow>();
        var total = await grid.ReadSingleAsync<int>();

        return new EntryPage(rows.Select(ToEntry).ToList(), total);
    }

    private static string BuildWhere(EntrySearchCriteria criteria)
    {
        var clauses = new List<string>(3);
        if (criteria.From.HasValue)
        {
            clauses.Add("entry_date >= @From");
        }

        if (criteria.To.HasValue)
        {
            clauses.Add("entry_date <= @To");
        }

        if (criteria.Type.HasValue)
        {
            clauses.Add("type = @Type");
        }

        return clauses.Count == 0 ? string.Empty : new StringBuilder(" WHERE ").AppendJoin(" AND ", clauses).ToString();
    }

    private static Entry ToEntry(EntryRow row) =>
        Entry.Restore(
            row.PublicId,
            Enum.Parse<EntryType>(row.Type),
            row.Amount,
            row.EntryDate,
            row.Description,
            new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)));
}
