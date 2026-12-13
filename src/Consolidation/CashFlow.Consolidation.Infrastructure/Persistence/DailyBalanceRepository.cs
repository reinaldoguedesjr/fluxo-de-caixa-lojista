using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Entries;
using Dapper;
using Npgsql;

namespace CashFlow.Consolidation.Infrastructure.Persistence;

/// <summary>
/// Persistência do saldo diário com Dapper. <see cref="ApplyOnceAsync"/> grava a inbox e o UPSERT na mesma transação,
/// em <c>READ COMMITTED</c>: a PK da inbox decide a duplicata e o lock de linha do UPSERT serializa o mesmo dia.
/// Não há lock otimista nem <c>SELECT ... FOR UPDATE</c> (proposta de mensageria §6.3).
/// </summary>
public sealed class DailyBalanceRepository(NpgsqlDataSource dataSource, TimeProvider timeProvider) : IDailyBalanceRepository
{
    public async Task<ConsolidationOutcome> ApplyOnceAsync(Guid messageId, BalanceEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var inserted = await connection.ExecuteAsync(new CommandDefinition(
            DailyBalanceSql.InsertProcessedMessage,
            new { MessageId = messageId, entry.EntryId, EntryDate = entry.Date },
            transaction,
            cancellationToken: cancellationToken));

        if (inserted == 0)
        {
            // Mensagem ou lançamento já vistos: nada a somar. O rollback é só higiene; nada foi escrito.
            await transaction.RollbackAsync(cancellationToken);
            return ConsolidationOutcome.AlreadyProcessed;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            DailyBalanceSql.UpsertDailyBalance,
            new { EntryDate = entry.Date, Credit = entry.CreditAmount, Debit = entry.DebitAmount, Now = timeProvider.GetUtcNow() },
            transaction,
            cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);
        return ConsolidationOutcome.Applied;
    }

    public async Task<BalancePeriod> GetPeriodAsync(DateOnly firstDate, DateOnly lastDate, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var grid = await connection.QueryMultipleAsync(new CommandDefinition(
            DailyBalanceSql.SelectPeriod,
            new { From = firstDate, To = lastDate },
            cancellationToken: cancellationToken));

        var openingBalance = await grid.ReadSingleAsync<decimal>();
        var rows = await grid.ReadAsync<DailyBalanceRow>();

        return new BalancePeriod(openingBalance, rows.Select(ToBalance).ToList());
    }

    private static DailyBalance ToBalance(DailyBalanceRow row) =>
        DailyBalance.Restore(
            row.EntryDate,
            row.TotalCredits,
            row.TotalDebits,
            row.EntriesCount,
            new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc)));
}
