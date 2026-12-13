using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Exceptions;

namespace CashFlow.Consolidation.Domain.Entries;

/// <summary>
/// Lançamento tal como a consolidação o entende: a contribuição de um lançamento da gestão para o saldo de um dia.
/// Nasce de um evento já desserializado e aplica as invariantes que tornam o evento inválido (poison) caso falhem.
/// </summary>
public sealed class BalanceEntry
{
    private BalanceEntry(Guid entryId, EntryType type, decimal amount, DateOnly date)
    {
        EntryId = entryId;
        Type = type;
        Amount = amount;
        Date = date;
    }

    /// <summary>Identificador público do lançamento na gestão; segunda chave de unicidade da inbox.</summary>
    public Guid EntryId { get; }

    public EntryType Type { get; }

    /// <summary>Valor positivo com duas casas; o sinal vem do tipo.</summary>
    public decimal Amount { get; }

    /// <summary>Dia contábil ao qual o lançamento pertence.</summary>
    public DateOnly Date { get; }

    /// <summary>Quanto o lançamento soma aos créditos do dia: o valor se for crédito, zero se for débito.</summary>
    public decimal CreditAmount => Type == EntryType.Credit ? Amount : 0m;

    /// <summary>Quanto o lançamento soma aos débitos do dia: o valor se for débito, zero se for crédito.</summary>
    public decimal DebitAmount => Type == EntryType.Debit ? Amount : 0m;

    /// <exception cref="BalanceEntryValidationException">Alguma invariante foi violada; a mensagem de origem é inválida.</exception>
    public static BalanceEntry Create(Guid entryId, EntryType type, decimal amount, DateOnly date)
    {
        if (entryId == Guid.Empty)
        {
            throw new BalanceEntryValidationException(BalanceRules.EntryIdField, "O identificador do lançamento é obrigatório.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new BalanceEntryValidationException(BalanceRules.TypeField, "O tipo do lançamento deve ser Credit ou Debit.");
        }

        if (amount < BalanceRules.MinAmount)
        {
            throw new BalanceEntryValidationException(BalanceRules.AmountField, "O valor deve ser maior que zero.");
        }

        if (amount > BalanceRules.MaxAmount)
        {
            throw new BalanceEntryValidationException(BalanceRules.AmountField, $"O valor não pode exceder {BalanceRules.MaxAmount:0.00}.");
        }

        // Compara pelo valor, não pela escala: 10.000m é aceito (vale 10,00); 10.001m é rejeitado.
        var normalizedAmount = decimal.Round(amount, BalanceRules.AmountScale, MidpointRounding.ToEven);
        if (normalizedAmount != amount)
        {
            throw new BalanceEntryValidationException(BalanceRules.AmountField, "O valor deve ter no máximo duas casas decimais.");
        }

        return new BalanceEntry(entryId, type, normalizedAmount, date);
    }
}
