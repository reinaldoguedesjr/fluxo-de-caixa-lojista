using System.Globalization;
using System.Text;
using System.Text.Json;
using CashFlow.Consolidation.Application.Contracts;
using RabbitMQ.Client;

namespace CashFlow.TestSupport.RabbitMq;

/// <summary>Fabrica eventos <c>entry.recorded.v1</c> e as propriedades AMQP como a gestão os publica.</summary>
public static class TestEvents
{
    public static EntryRecordedV1 EntryRecorded(DateOnly entryDate, string type, decimal amount, Guid? entryId = null, Guid? eventId = null) =>
        new(eventId ?? Guid.CreateVersion7(), entryId ?? Guid.CreateVersion7(), type, amount, entryDate, DateTimeOffset.UtcNow);

    public static EntryRecordedV1 Credit(DateOnly entryDate, decimal amount) => EntryRecorded(entryDate, "Credit", amount);

    public static EntryRecordedV1 Debit(DateOnly entryDate, decimal amount) => EntryRecorded(entryDate, "Debit", amount);

    public static byte[] Body(EntryRecordedV1 integrationEvent) => JsonSerializer.SerializeToUtf8Bytes(integrationEvent, EventSerializerOptions.Default);

    public static byte[] Body(string json) => Encoding.UTF8.GetBytes(json);

    /// <summary>Propriedades idênticas às do publisher da gestão; <paramref name="messageId"/> e <paramref name="type"/> permitem forjar mensagens inválidas.</summary>
    public static BasicProperties Properties(Guid messageId, string? type = EntryRecordedV1.MessageType) => Properties(messageId.ToString(), type);

    public static BasicProperties Properties(string? messageId, string? type = EntryRecordedV1.MessageType)
    {
        var properties = new BasicProperties
        {
            ContentType = "application/json",
            ContentEncoding = "utf-8",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            AppId = "test-support",
        };
        if (messageId is not null)
        {
            properties.MessageId = messageId;
        }

        if (type is not null)
        {
            properties.Type = type;
        }

        return properties;
    }

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
