namespace CashFlow.Management.Domain.Entries;

/// <summary>
/// Natureza do lançamento. O sinal nunca vai no valor: um débito é um valor positivo com tipo <see cref="Debit"/>,
/// o que evita ambiguidade na borda e nos relatórios.
/// </summary>
public enum EntryType
{
    /// <summary>Entrada de dinheiro no caixa.</summary>
    Credit = 1,

    /// <summary>Saída de dinheiro do caixa.</summary>
    Debit = 2,
}
