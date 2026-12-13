using CashFlow.Management.Domain.Exceptions;

namespace CashFlow.Management.Domain.Entries;

/// <summary>
/// Lançamento de caixa do lojista. Imutável após criado (premissa P4): correção é um novo lançamento do tipo oposto.
/// Toda instância válida nasce por <see cref="Record"/>, que aplica as invariantes; <see cref="Restore"/> existe só
/// para a persistência recompor um lançamento já validado no passado.
/// </summary>
public sealed class Entry
{
    private Entry(Guid id, EntryType type, decimal amount, DateOnly date, string? description, DateTimeOffset createdAt)
    {
        Id = id;
        Type = type;
        Amount = amount;
        Date = date;
        Description = description;
        CreatedAt = createdAt;
    }

    /// <summary>Identificador público (UUID v7, ordenável por tempo), exposto na API e no evento.</summary>
    public Guid Id { get; }

    public EntryType Type { get; }

    /// <summary>Valor sempre positivo, com no máximo duas casas decimais.</summary>
    public decimal Amount { get; }

    /// <summary>Data contábil informada pelo cliente, sem hora e sem fuso (premissa P6).</summary>
    public DateOnly Date { get; }

    public string? Description { get; }

    /// <summary>Instante de registro no servidor, em UTC, com precisão de microssegundo. Serve à auditoria, não ao cálculo de saldo.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Registra um novo lançamento aplicando as invariantes de valor, data e descrição.
    /// </summary>
    /// <param name="type">Natureza do lançamento.</param>
    /// <param name="amount">Valor positivo com até duas casas decimais; o valor é normalizado para escala 2.</param>
    /// <param name="date">Data contábil; não pode ser posterior a <paramref name="today"/>.</param>
    /// <param name="description">Texto livre opcional; espaços nas pontas são removidos e texto vazio vira nulo.</param>
    /// <param name="today">Data de hoje no fuso de negócio, decidida pela aplicação (premissa P6).</param>
    /// <param name="createdAt">Instante atual segundo o relógio da aplicação.</param>
    /// <exception cref="EntryValidationException">Alguma invariante foi violada.</exception>
    public static Entry Record(EntryType type, decimal amount, DateOnly date, string? description, DateOnly today, DateTimeOffset createdAt)
    {
        if (!Enum.IsDefined(type))
        {
            throw new EntryValidationException(EntryRules.TypeField, "O tipo do lançamento deve ser Credit ou Debit.");
        }

        if (amount < EntryRules.MinAmount)
        {
            throw new EntryValidationException(EntryRules.AmountField, "O valor deve ser maior que zero.");
        }

        if (amount > EntryRules.MaxAmount)
        {
            throw new EntryValidationException(EntryRules.AmountField, $"O valor não pode exceder {EntryRules.MaxAmount:0.00}.");
        }

        // Compara pelo valor, não pela escala: 10.000m é aceito (vale 10,00); 10.001m é rejeitado.
        var normalizedAmount = decimal.Round(amount, EntryRules.AmountScale, MidpointRounding.ToEven);
        if (normalizedAmount != amount)
        {
            throw new EntryValidationException(EntryRules.AmountField, "O valor deve ter no máximo duas casas decimais.");
        }

        if (date > today)
        {
            throw new EntryValidationException(EntryRules.DateField, "A data do lançamento não pode ser futura.");
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (normalizedDescription is { Length: > EntryRules.MaxDescriptionLength })
        {
            throw new EntryValidationException(
                EntryRules.DescriptionField,
                $"A descrição deve ter no máximo {EntryRules.MaxDescriptionLength} caracteres.");
        }

        return new Entry(Guid.CreateVersion7(createdAt), type, normalizedAmount, date, normalizedDescription, TruncateToMicroseconds(createdAt));
    }

    // O banco guarda timestamptz com precisão de microssegundo; truncar aqui garante que o lançamento devolvido no
    // registro seja idêntico ao lido depois, em vez de diferir nos últimos 100 nanossegundos.
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % (TimeSpan.TicksPerMillisecond / 1000)), TimeSpan.Zero);
    }

    /// <summary>
    /// Recompõe um lançamento a partir da persistência, sem revalidar: os dados já passaram por <see cref="Record"/>
    /// quando foram gravados, e revalidar aqui faria um registro antigo falhar se uma regra mudasse depois.
    /// </summary>
    public static Entry Restore(Guid id, EntryType type, decimal amount, DateOnly date, string? description, DateTimeOffset createdAt) =>
        new(id, type, amount, date, description, createdAt);
}
