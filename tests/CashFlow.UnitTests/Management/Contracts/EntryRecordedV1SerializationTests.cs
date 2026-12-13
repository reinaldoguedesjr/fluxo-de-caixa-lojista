using System.Text.Json;
using CashFlow.Management.Application.Contracts;

namespace CashFlow.UnitTests.Management.Contracts;

/// <summary>
/// Forma no fio do evento <c>entry.recorded.v1</c>. O teste de compatibilidade com a cópia do consumidor entra
/// quando a consolidação existir (etapa 4).
/// </summary>
public sealed class EntryRecordedV1SerializationTests
{
    private static readonly EntryRecordedV1 Sample = new(
        EventId: Guid.Parse("019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6b"),
        EntryId: Guid.Parse("019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6c"),
        Type: "Credit",
        Amount: 1000.00m,
        EntryDate: new DateOnly(2026, 12, 12),
        OccurredAt: new DateTimeOffset(2026, 12, 12, 14, 3, 11, 123, TimeSpan.Zero));

    [Fact]
    public void Serializa_em_camel_case_com_os_nomes_do_sdd()
    {
        var json = JsonSerializer.Serialize(Sample, EventSerializerOptions.Default);

        json.Should().Be(
            "{\"eventId\":\"019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6b\","
            + "\"entryId\":\"019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6c\","
            + "\"type\":\"Credit\","
            + "\"amount\":1000.00,"
            + "\"entryDate\":\"2026-12-12\","
            + "\"occurredAt\":\"2026-12-12T14:03:11.123+00:00\"}");
    }

    [Fact]
    public void Round_trip_preserva_todos_os_campos()
    {
        var json = JsonSerializer.Serialize(Sample, EventSerializerOptions.Default);

        var restored = JsonSerializer.Deserialize<EntryRecordedV1>(json, EventSerializerOptions.Default);

        restored.Should().Be(Sample);
    }

    [Theory]
    [InlineData("eventId")]
    [InlineData("entryId")]
    [InlineData("type")]
    [InlineData("amount")]
    [InlineData("entryDate")]
    [InlineData("occurredAt")]
    public void Campo_obrigatorio_ausente_e_erro_de_desserializacao(string missingField)
    {
        var node = JsonSerializer.SerializeToNode(Sample, EventSerializerOptions.Default)!.AsObject();
        node.Remove(missingField);

        var act = () => JsonSerializer.Deserialize<EntryRecordedV1>(node.ToJsonString(), EventSerializerOptions.Default);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void Tipo_nulo_e_erro_de_desserializacao()
    {
        var node = JsonSerializer.SerializeToNode(Sample, EventSerializerOptions.Default)!.AsObject();
        node["type"] = null;

        var act = () => JsonSerializer.Deserialize<EntryRecordedV1>(node.ToJsonString(), EventSerializerOptions.Default);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void Routing_key_e_estavel()
    {
        EntryRecordedV1.MessageType.Should().Be("entry.recorded.v1");
    }
}
