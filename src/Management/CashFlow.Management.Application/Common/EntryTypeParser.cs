using CashFlow.Management.Domain.Entries;

namespace CashFlow.Management.Application.Common;

/// <summary>
/// Converte o texto da borda em <see cref="EntryType"/> aceitando só os nomes (<c>Credit</c>, <c>Debit</c>), sem
/// distinguir maiúsculas. <see cref="Enum.TryParse{TEnum}(string?, bool, out TEnum)"/> não serve aqui porque aceita
/// "1" e "2", e o contrato da API é textual.
/// </summary>
public static class EntryTypeParser
{
    public static bool TryParse(string? text, out EntryType type)
    {
        foreach (var candidate in Enum.GetValues<EntryType>())
        {
            if (string.Equals(candidate.ToString(), text?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                type = candidate;
                return true;
            }
        }

        type = default;
        return false;
    }

    /// <summary>Para uso após a validação, quando o texto já se sabe válido.</summary>
    public static EntryType Parse(string? text) =>
        TryParse(text, out var type)
            ? type
            : throw new ArgumentException($"Tipo de lançamento inválido: '{text}'.", nameof(text));
}
