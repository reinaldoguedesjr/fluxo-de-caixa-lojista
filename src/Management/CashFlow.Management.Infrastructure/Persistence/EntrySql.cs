namespace CashFlow.Management.Infrastructure.Persistence;

/// <summary>SQL do agregado de lançamentos. Explícito de propósito: o que vai ao banco é o que está escrito aqui.</summary>
internal static class EntrySql
{
    public const string Insert = """
        INSERT INTO management.entries (public_id, type, amount, entry_date, description, created_at)
        VALUES (@Id, @Type, @Amount, @Date, @Description, @CreatedAt);
        """;

    public const string InsertOutbox = """
        INSERT INTO management.outbox_messages (message_id, message_type, payload, correlation_id, occurred_at, trace_parent)
        VALUES (@MessageId, @MessageType, @Payload::jsonb, @CorrelationId, @OccurredAt, @TraceParent);
        """;

    public const string SelectColumns = """
        SELECT public_id   AS PublicId,
               type        AS Type,
               amount      AS Amount,
               entry_date  AS EntryDate,
               description AS Description,
               created_at  AS CreatedAt
          FROM management.entries
        """;

    public const string SelectById = SelectColumns + " WHERE public_id = @Id;";

    /// <summary>Ordenação estável por data contábil e ordem de inserção, como pede o contrato da API.</summary>
    public const string OrderAndPage = " ORDER BY entry_date, id LIMIT @PageSize OFFSET @Offset;";

    public const string CountPrefix = "SELECT count(*) FROM management.entries";
}
