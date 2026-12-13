using System.Diagnostics;
using System.Text;
using RabbitMQ.Client;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;

/// <summary>
/// Cabeçalhos AMQP de rastreamento (W3C Trace Context). O cliente grava valores textuais como <c>longstr</c>, e eles
/// voltam como <c>byte[]</c> na entrega; a leitura aceita as duas formas e descarta o que não for um
/// <c>traceparent</c> válido, para que um produtor estranho não quebre o consumo.
/// </summary>
public static class AmqpHeaders
{
    public const string TraceParent = "traceparent";

    /// <summary>Grava o <c>traceparent</c> na mensagem; valores vazios são ignorados.</summary>
    public static void SetTraceParent(BasicProperties properties, string? traceParent)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (string.IsNullOrWhiteSpace(traceParent))
        {
            return;
        }

        properties.Headers ??= new Dictionary<string, object?>(StringComparer.Ordinal);
        properties.Headers[TraceParent] = traceParent;
    }

    /// <summary>O <c>traceparent</c> da entrega, ou nulo se ausente ou fora do formato W3C.</summary>
    public static string? GetTraceParent(IReadOnlyBasicProperties properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (properties.Headers is not { } headers || !headers.TryGetValue(TraceParent, out var raw))
        {
            return null;
        }

        var value = raw switch
        {
            string text => text,
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            _ => null,
        };

        return value is not null && ActivityContext.TryParse(value, null, isRemote: true, out _) ? value : null;
    }
}
