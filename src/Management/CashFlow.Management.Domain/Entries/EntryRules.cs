namespace CashFlow.Management.Domain.Entries;

/// <summary>
/// Limites numéricos e textuais de um lançamento (premissa P5 do SDD). Centralizados aqui para que o validador de
/// borda da aplicação e as invariantes da entidade usem exatamente os mesmos números.
/// </summary>
public static class EntryRules
{
    /// <summary>Casas decimais aceitas no valor; corresponde a <c>numeric(18,2)</c> no banco.</summary>
    public const int AmountScale = 2;

    /// <summary>Maior valor representável em <c>numeric(18,2)</c>.</summary>
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    /// <summary>Menor valor aceito: um centavo. Lançamento de valor zero não representa movimento de caixa.</summary>
    public const decimal MinAmount = 0.01m;

    /// <summary>Tamanho máximo da descrição livre.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>Nome dos campos como aparecem na API, usados nas mensagens de erro para apontar o campo certo.</summary>
    public const string TypeField = "type";

    /// <inheritdoc cref="TypeField"/>
    public const string AmountField = "amount";

    /// <inheritdoc cref="TypeField"/>
    public const string DateField = "date";

    /// <inheritdoc cref="TypeField"/>
    public const string DescriptionField = "description";
}
