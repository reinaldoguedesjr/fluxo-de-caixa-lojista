namespace CashFlow.Consolidation.Infrastructure.Persistence;

/// <summary>
/// SQL da consolidação. Explícito de propósito: o par inbox + UPSERT é o centro da garantia de efeito único (ADR-0008),
/// e merece ser lido como está.
/// </summary>
internal static class DailyBalanceSql
{
    /// <summary>
    /// Inbox. <c>ON CONFLICT DO NOTHING</c> sem alvo cobre a PK (<c>message_id</c>) e o índice único (<c>entry_id</c>):
    /// zero linhas significa que a mensagem ou o lançamento já foram vistos. Duas transações concorrentes com a mesma
    /// chave são serializadas pelo próprio PostgreSQL: a segunda espera a primeira terminar e então não insere nada.
    /// </summary>
    public const string InsertProcessedMessage = """
        INSERT INTO consolidation.processed_messages (message_id, entry_id, entry_date)
        VALUES (@MessageId, @EntryId, @EntryDate)
        ON CONFLICT DO NOTHING;
        """;

    /// <summary>UPSERT atômico do dia: o lock de linha serializa lançamentos concorrentes do mesmo dia sem lock otimista.</summary>
    public const string UpsertDailyBalance = """
        INSERT INTO consolidation.daily_balances (entry_date, total_credits, total_debits, entries_count, created_at, updated_at)
        VALUES (@EntryDate, @Credit, @Debit, 1, @Now, @Now)
        ON CONFLICT (entry_date) DO UPDATE
           SET total_credits = daily_balances.total_credits + EXCLUDED.total_credits,
               total_debits  = daily_balances.total_debits  + EXCLUDED.total_debits,
               entries_count = daily_balances.entries_count + 1,
               updated_at    = EXCLUDED.updated_at;
        """;

    /// <summary>Acumulado antes do período e os dias com lançamentos dentro dele, em uma ida ao banco.</summary>
    public const string SelectPeriod = """
        SELECT COALESCE(SUM(total_credits - total_debits), 0)
          FROM consolidation.daily_balances
         WHERE entry_date < @From;

        SELECT entry_date    AS EntryDate,
               total_credits AS TotalCredits,
               total_debits  AS TotalDebits,
               entries_count AS EntriesCount,
               updated_at    AS UpdatedAt
          FROM consolidation.daily_balances
         WHERE entry_date BETWEEN @From AND @To
         ORDER BY entry_date;
        """;
}
