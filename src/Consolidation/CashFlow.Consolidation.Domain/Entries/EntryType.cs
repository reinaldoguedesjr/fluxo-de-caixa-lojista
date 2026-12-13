namespace CashFlow.Consolidation.Domain.Entries;

/// <summary>
/// Natureza do lançamento recebido da gestão. Cópia própria do contexto: a consolidação não referencia o domínio da
/// gestão (ADR-0002); o teste de contrato garante que os nomes continuam iguais.
/// </summary>
public enum EntryType
{
    /// <summary>Entrada de dinheiro no caixa.</summary>
    Credit = 1,

    /// <summary>Saída de dinheiro do caixa.</summary>
    Debit = 2,
}
