using System.Text.Json;
using Consumer = CashFlow.Consolidation.Application.Contracts;
using Producer = CashFlow.Management.Application.Contracts;

namespace CashFlow.UnitTests.Consolidation.Contracts;

/// <summary>
/// Teste de contrato entre as duas cópias do evento (decisão D8): o que a gestão serializa, a consolidação lê sem
/// perda, e vice-versa. Se alguém mudar uma cópia e não a outra, este teste quebra antes do broker.
/// </summary>
public sealed class EntryRecordedContractTests
{
    private static readonly Producer.EntryRecordedV1 ProducerSample = new(
        EventId: Guid.Parse("019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6b"),
        EntryId: Guid.Parse("019b1a2b-3c4d-7e8f-9a0b-1c2d3e4f5a6c"),
        Type: "Credit",
        Amount: 1000.00m,
        EntryDate: new DateOnly(2026, 12, 12),
        OccurredAt: new DateTimeOffset(2026, 12, 12, 14, 3, 11, 123, TimeSpan.Zero));

    [Fact]
    public void O_que_o_produtor_escreve_o_consumidor_le_sem_perda()
    {
        var json = JsonSerializer.Serialize(ProducerSample, Producer.EventSerializerOptions.Default);

        var consumed = JsonSerializer.Deserialize<Consumer.EntryRecordedV1>(json, Consumer.EventSerializerOptions.Default);

        consumed.Should().BeEquivalentTo(ProducerSample);
    }

    [Fact]
    public void O_que_o_consumidor_escreve_o_produtor_le_sem_perda()
    {
        var consumerSample = new Consumer.EntryRecordedV1(ProducerSample.EventId, ProducerSample.EntryId, "Debit", 0.01m, ProducerSample.EntryDate, ProducerSample.OccurredAt);
        var json = JsonSerializer.Serialize(consumerSample, Consumer.EventSerializerOptions.Default);

        var produced = JsonSerializer.Deserialize<Producer.EntryRecordedV1>(json, Producer.EventSerializerOptions.Default);

        produced.Should().BeEquivalentTo(consumerSample);
    }

    [Fact]
    public void As_duas_copias_geram_exatamente_o_mesmo_json()
    {
        var fromProducer = JsonSerializer.Serialize(ProducerSample, Producer.EventSerializerOptions.Default);
        var fromConsumer = JsonSerializer.Serialize(
            JsonSerializer.Deserialize<Consumer.EntryRecordedV1>(fromProducer, Consumer.EventSerializerOptions.Default),
            Consumer.EventSerializerOptions.Default);

        fromConsumer.Should().Be(fromProducer);
    }

    [Fact]
    public void Routing_key_e_nomes_de_tipo_sao_iguais_nos_dois_lados()
    {
        Consumer.EntryRecordedV1.MessageType.Should().Be(Producer.EntryRecordedV1.MessageType);

        var producerTypes = Enum.GetNames<CashFlow.Management.Domain.Entries.EntryType>();
        var consumerTypes = Enum.GetNames<CashFlow.Consolidation.Domain.Entries.EntryType>();
        consumerTypes.Should().BeEquivalentTo(producerTypes, "o consumidor compara o texto do tipo de forma exata");
    }

    [Fact]
    public void Campo_faltando_e_erro_no_consumidor_nao_valor_padrao()
    {
        var node = JsonSerializer.SerializeToNode(ProducerSample, Producer.EventSerializerOptions.Default)!.AsObject();
        node.Remove("amount");

        var act = () => JsonSerializer.Deserialize<Consumer.EntryRecordedV1>(node.ToJsonString(), Consumer.EventSerializerOptions.Default);

        act.Should().Throw<JsonException>("um lançamento de zero reais silencioso seria pior do que uma mensagem na DLQ");
    }
}
