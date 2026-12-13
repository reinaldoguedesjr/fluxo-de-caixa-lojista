using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.Consolidation.Application.Common;

/// <summary>
/// Converte o texto do evento em <see cref="EntryType"/>. Estrito de propósito: só os nomes exatos do contrato
/// (<c>Credit</c>, <c>Debit</c>). Um produtor que mude a grafia está quebrando o contrato, e a mensagem é inválida.
/// </summary>
public static class EntryTypeParser
{
    public static bool TryParse(string? text, out EntryType type)
    {
        foreach (var candidate in Enum.GetValues<EntryType>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.Ordinal))
            {
                type = candidate;
                return true;
            }
        }

        type = default;
        return false;
    }
}
