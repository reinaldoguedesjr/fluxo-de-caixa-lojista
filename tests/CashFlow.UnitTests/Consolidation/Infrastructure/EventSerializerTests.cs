using System.Text;
using System.Text.Json;
using CashFlow.Consolidation.Application.Contracts;
using CashFlow.Consolidation.Infrastructure.Messaging;
using RabbitMQ.Client;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

/// <summary>Validação estrita da entrega AMQP (SDD §8.3): o que não é o contrato é poison, nunca um valor padrão.</summary>
public sealed class EventSerializerTests
{
    private static readonly EntryRecordedV1 Valid = new(
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        "Credit",
        150.25m,
        new DateOnly(2026, 12, 12),
        new DateTimeOffset(2026, 12, 12, 15, 30, 0, TimeSpan.Zero));

    [Fact]
    public void Mensagem_valida_e_devolvida_como_evento()
    {
        var result = EventSerializer.Deserialize(Properties(Valid.EventId.ToString()), Body(Valid));

        result.Should().Be(Valid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("entry.recorded.v2")]
    [InlineData("Entry.Recorded.V1")]
    public void Tipo_diferente_do_contrato_e_poison(string? type)
    {
        var act = () => EventSerializer.Deserialize(Properties(Valid.EventId.ToString(), type), Body(Valid));

        act.Should().Throw<PoisonMessageException>().WithMessage("*Tipo de mensagem não suportado*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("não é guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Message_id_ausente_ou_invalido_e_poison(string? messageId)
    {
        var act = () => EventSerializer.Deserialize(Properties(messageId), Body(Valid));

        act.Should().Throw<PoisonMessageException>().WithMessage("*message_id ausente ou inválido*");
    }

    [Fact]
    public void Message_id_diferente_do_event_id_do_corpo_e_poison()
    {
        var act = () => EventSerializer.Deserialize(Properties(Guid.CreateVersion7().ToString()), Body(Valid));

        act.Should().Throw<PoisonMessageException>().WithMessage("*difere do eventId*");
    }

    [Theory]
    [InlineData("{ isso não é json")]
    [InlineData("{}")]
    [InlineData("""{"eventId":"x"}""")]
    [InlineData("[]")]
    public void Corpo_fora_do_contrato_e_poison(string body)
    {
        var act = () => EventSerializer.Deserialize(Properties(Valid.EventId.ToString()), Encoding.UTF8.GetBytes(body));

        act.Should().Throw<PoisonMessageException>().WithMessage("*não respeita o contrato*").WithInnerException<JsonException>();
    }

    [Fact]
    public void Campo_obrigatorio_ausente_e_poison_e_nao_vira_zero()
    {
        var withoutAmount = JsonSerializer.SerializeToNode(Valid, EventSerializerOptions.Default)!.AsObject();
        withoutAmount.Remove("amount");

        var act = () => EventSerializer.Deserialize(Properties(Valid.EventId.ToString()), Encoding.UTF8.GetBytes(withoutAmount.ToJsonString()));

        act.Should().Throw<PoisonMessageException>();
    }

    [Fact]
    public void Corpo_null_e_poison()
    {
        var act = () => EventSerializer.Deserialize(Properties(Valid.EventId.ToString()), "null"u8.ToArray());

        act.Should().Throw<PoisonMessageException>().WithMessage("*vazio*");
    }

    private static BasicProperties Properties(string? messageId, string? type = EntryRecordedV1.MessageType)
    {
        var properties = new BasicProperties();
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

    private static byte[] Body(EntryRecordedV1 integrationEvent) => JsonSerializer.SerializeToUtf8Bytes(integrationEvent, EventSerializerOptions.Default);
}
