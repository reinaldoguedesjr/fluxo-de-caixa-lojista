namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>SQL da Outbox. O claim é o centro da solução de concorrência entre réplicas e por isso fica explícito.</summary>
internal static class OutboxSql
{
    /// <summary>
    /// <c>FOR UPDATE SKIP LOCKED</c> faz duas réplicas no mesmo instante pegarem linhas diferentes; o lease em
    /// <c>locked_until</c> impede que outra réplica repita a mesma linha enquanto esta publica, e expira sozinho se o
    /// processo morrer no meio. A reivindicação já conta como tentativa.
    /// </summary>
    public const string Claim = """
        WITH claimed AS (
            SELECT id
              FROM management.outbox_messages
             WHERE published_at IS NULL
               AND (locked_until IS NULL OR locked_until <= now())
             ORDER BY id
             LIMIT @BatchSize
             FOR UPDATE SKIP LOCKED)
        UPDATE management.outbox_messages AS m
           SET locked_until = now() + @Lease,
               attempts     = m.attempts + 1
          FROM claimed
         WHERE m.id = claimed.id
        RETURNING m.id             AS Id,
                  m.message_id     AS MessageId,
                  m.message_type   AS MessageType,
                  m.payload::text  AS Payload,
                  m.correlation_id AS CorrelationId,
                  m.occurred_at    AS OccurredAt,
                  m.attempts       AS Attempts,
                  m.trace_parent   AS TraceParent;
        """;

    /// <summary>Usa o índice parcial das pendentes; roda a cada amostra e a cada /health.</summary>
    public const string Backlog = """
        SELECT count(*)        AS Pending,
               min(created_at) AS OldestCreatedAt
          FROM management.outbox_messages
         WHERE published_at IS NULL;
        """;

    public const string MarkPublished = """
        UPDATE management.outbox_messages
           SET published_at = now(),
               locked_until = NULL,
               last_error   = NULL
         WHERE id = ANY(@Ids);
        """;

    /// <summary>O lease vira o agendamento da próxima tentativa: a linha só volta a ser elegível depois dele.</summary>
    public const string RecordFailure = """
        UPDATE management.outbox_messages
           SET locked_until = now() + @RetryAfter,
               last_error   = @Error
         WHERE id = @Id;
        """;

    /// <summary>Linhas não tentadas devolvem a tentativa contada no claim.</summary>
    public const string Release = """
        UPDATE management.outbox_messages
           SET locked_until = NULL,
               attempts     = attempts - 1
         WHERE id = ANY(@Ids)
           AND published_at IS NULL;
        """;
}
