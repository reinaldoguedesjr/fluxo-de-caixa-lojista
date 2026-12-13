using System.Text.Json;
using CashFlow.Consolidation.Application.Contracts;
using RabbitMQ.Client;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Traduz uma entrega AMQP no evento do contrato. Estrito de propósito (SDD §8.3): tipo diferente de
/// <c>entry.recorded.v1</c>, <c>message_id</c> ausente ou diferente do <c>eventId</c> do corpo, e JSON fora do contrato
/// são poison, não valores padrão.
/// </summary>
public static class EventSerializer
{
    public static EntryRecordedV1 Deserialize(IReadOnlyBasicProperties properties, ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(properties);

        if (!string.Equals(properties.Type, EntryRecordedV1.MessageType, StringComparison.Ordinal))
        {
            throw new PoisonMessageException($"Tipo de mensagem não suportado: '{properties.Type ?? "(ausente)"}'. Esperado '{EntryRecordedV1.MessageType}'.");
        }

        if (!Guid.TryParse(properties.MessageId, out var messageId) || messageId == Guid.Empty)
        {
            throw new PoisonMessageException($"message_id ausente ou inválido: '{properties.MessageId ?? "(ausente)"}'.");
        }

        EntryRecordedV1? integrationEvent;
        try
        {
            integrationEvent = JsonSerializer.Deserialize<EntryRecordedV1>(body.Span, EventSerializerOptions.Default);
        }
        catch (JsonException exception)
        {
            throw new PoisonMessageException("Corpo da mensagem não respeita o contrato entry.recorded.v1.", exception);
        }

        if (integrationEvent is null)
        {
            throw new PoisonMessageException("Corpo da mensagem vazio.");
        }

        if (integrationEvent.EventId != messageId)
        {
            throw new PoisonMessageException($"message_id '{messageId}' difere do eventId '{integrationEvent.EventId}' do corpo.");
        }

        return integrationEvent;
    }
}
