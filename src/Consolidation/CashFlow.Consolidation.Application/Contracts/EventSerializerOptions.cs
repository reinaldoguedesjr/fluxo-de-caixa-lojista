using System.Text.Json;
using System.Text.Json.Serialization;

namespace CashFlow.Consolidation.Application.Contracts;

/// <summary>
/// Opções de serialização dos eventos de integração. Estritas de propósito: campo obrigatório ausente ou nulo é erro
/// de desserialização, nunca um valor padrão silencioso que viraria um lançamento de zero reais na consolidação.
/// </summary>
public static class EventSerializerOptions
{
    public static JsonSerializerOptions Default { get; } = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };
}
