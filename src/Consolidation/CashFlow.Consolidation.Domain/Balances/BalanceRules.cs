namespace CashFlow.Consolidation.Domain.Balances;

/// <summary>
/// Limites da consolidação. Os de valor repetem os da gestão de propósito: um evento fora deles é uma mensagem
/// inválida (poison), não um valor a ser aceito com arredondamento.
/// </summary>
public static class BalanceRules
{
    /// <summary>Casas decimais do valor de um lançamento; corresponde a <c>numeric(18,2)</c> na origem.</summary>
    public const int AmountScale = 2;

    /// <summary>Menor valor aceito em um lançamento: um centavo.</summary>
    public const decimal MinAmount = 0.01m;

    /// <summary>Maior valor de um lançamento, como na gestão. Os totais do dia usam <c>numeric(20,2)</c> e cabem mais.</summary>
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    /// <summary>Maior período consultável de uma vez, em dias (SDD §7.2).</summary>
    public const int MaxPeriodDays = 366;

    /// <summary>Nome dos campos como aparecem no evento e na API, para as mensagens de erro apontarem o campo certo.</summary>
    public const string TypeField = "type";

    /// <inheritdoc cref="TypeField"/>
    public const string AmountField = "amount";

    /// <inheritdoc cref="TypeField"/>
    public const string EntryIdField = "entryId";
}
