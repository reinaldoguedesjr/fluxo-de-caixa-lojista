using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.Consolidation.Domain.Balances;

/// <summary>
/// Saldo consolidado de um dia: soma dos créditos, soma dos débitos e quantidade de lançamentos. Imutável; aplicar um
/// lançamento devolve um novo saldo. A soma é comutativa, então a ordem de chegada dos eventos não importa e um
/// lançamento retroativo atualiza o dia certo sem recalcular os demais (ADR-0010). O acumulado até o dia
/// (<c>closingBalance</c>) não mora aqui: é calculado na consulta a partir dos dias anteriores.
/// </summary>
public sealed class DailyBalance
{
    private DailyBalance(DateOnly date, decimal totalCredits, decimal totalDebits, int entriesCount, DateTimeOffset? consolidatedAt)
    {
        Date = date;
        TotalCredits = totalCredits;
        TotalDebits = totalDebits;
        EntriesCount = entriesCount;
        ConsolidatedAt = consolidatedAt;
    }

    public DateOnly Date { get; }

    public decimal TotalCredits { get; }

    public decimal TotalDebits { get; }

    public int EntriesCount { get; }

    /// <summary>Instante da última atualização; nulo em um dia sem lançamentos.</summary>
    public DateTimeOffset? ConsolidatedAt { get; }

    /// <summary>Resultado líquido do dia: créditos menos débitos. Negativo quando há mais débitos (CA-04).</summary>
    public decimal NetAmount => TotalCredits - TotalDebits;

    /// <summary>Dia sem nenhum lançamento consolidado: zeros e sem instante de consolidação (CA-06).</summary>
    public static DailyBalance Empty(DateOnly date) => new(date, 0m, 0m, 0, null);

    /// <summary>Recompõe o saldo a partir da persistência, sem revalidar.</summary>
    public static DailyBalance Restore(DateOnly date, decimal totalCredits, decimal totalDebits, int entriesCount, DateTimeOffset consolidatedAt) =>
        new(date, totalCredits, totalDebits, entriesCount, consolidatedAt);

    /// <summary>
    /// Soma a contribuição de um lançamento do mesmo dia. É a regra que o UPSERT em SQL reproduz; o teste de
    /// integração compara os dois para garantir que o banco e o domínio concordam.
    /// </summary>
    public DailyBalance Apply(BalanceEntry entry, DateTimeOffset consolidatedAt)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Date != Date)
        {
            throw new ArgumentException($"O lançamento é de {entry.Date:yyyy-MM-dd}, mas o saldo é de {Date:yyyy-MM-dd}.", nameof(entry));
        }

        return new DailyBalance(Date, TotalCredits + entry.CreditAmount, TotalDebits + entry.DebitAmount, EntriesCount + 1, consolidatedAt);
    }
}
