using System.Text.Json.Nodes;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.TestSupport;
using CashFlow.TestSupport.RabbitMq;
using RabbitMQ.Client;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Decisão D5 e cenário T21: estrutura declarada pelo código, parâmetros operacionais vindos da policy real.</summary>
[Collection("rabbitmq")]
public sealed class RabbitMqTopologyTests(RabbitMqContainerFixture rabbit)
{
    private RabbitMqTestServer Broker => rabbit.Broker;

    [Fact]
    public async Task Declaracao_e_idempotente_e_cria_filas_quorum_ligadas_aos_exchanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = await Broker.ConnectAsync("topology-test", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        await CashFlowTopology.DeclareAsync(channel, cancellationToken);
        await CashFlowTopology.DeclareAsync(channel, cancellationToken);

        channel.IsOpen.Should().BeTrue("redeclarar com os mesmos argumentos não fecha o canal");
        var work = await Broker.GetQueueAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken);
        var deadLetter = await Broker.GetQueueAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken);
        work["type"]!.GetValue<string>().Should().Be("quorum");
        deadLetter["type"]!.GetValue<string>().Should().Be("quorum");
        work["durable"]!.GetValue<bool>().Should().BeTrue();
        work["arguments"]!.AsObject().Should().ContainSingle().Which.Key.Should().Be("x-queue-type", "o código declara só o tipo; o resto é policy");
    }

    [Fact]
    public async Task Policy_efetiva_da_fila_de_trabalho_tem_as_seis_chaves_e_a_dlq_nao_tem_policy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.ResetTopologyAsync(cancellationToken);

        // A API de gerenciamento só expõe policy e definição efetiva depois da primeira emissão de estatísticas da fila.
        var work = await Eventually.ValueAsync(
            token => Broker.GetQueueAsync(CashFlowTopology.EntryRecordedQueue, token),
            queue => queue["effective_policy_definition"] is JsonObject definition && definition.Count > 0,
            TimeSpan.FromSeconds(15),
            "fila de trabalho com policy efetiva visível",
            cancellationToken);
        var deadLetter = await Eventually.ValueAsync(
            token => Broker.GetQueueAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, token),
            queue => queue["effective_policy_definition"] is JsonObject,
            TimeSpan.FromSeconds(15),
            "DLQ com definição efetiva visível",
            cancellationToken);

        work["policy"]!.GetValue<string>().Should().Be("consolidation-entry-recorded-work");
        var effective = work["effective_policy_definition"]!.AsObject();
        effective["delivery-limit"]!.GetValue<int>().Should().Be(10, "decisão D1");
        effective["dead-letter-exchange"]!.GetValue<string>().Should().Be(CashFlowTopology.DeadLetterExchange);
        effective["dead-letter-routing-key"]!.GetValue<string>().Should().Be(CashFlowTopology.EntryRecordedDeadLetterQueue);
        effective["dead-letter-strategy"]!.GetValue<string>().Should().Be("at-least-once");
        effective["overflow"]!.GetValue<string>().Should().Be("reject-publish");
        effective["max-length"]!.GetValue<int>().Should().Be(1_000_000);

        (deadLetter["policy"] as JsonValue)?.GetValue<string>().Should().BeNull("a DLQ não pode herdar DLX apontando para ela mesma");
        deadLetter["effective_policy_definition"]!.AsObject().Should().BeEmpty();
    }

    [Fact]
    public async Task Mensagem_publicada_no_exchange_chega_a_fila_de_trabalho_pela_routing_key()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.ResetTopologyAsync(cancellationToken);
        await using var connection = await Broker.ConnectAsync("topology-routing", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        await channel.BasicPublishAsync(CashFlowTopology.EventsExchange, CashFlowTopology.EntryRecordedRoutingKey, mandatory: false, new BasicProperties(), "{}"u8.ToArray(), cancellationToken);

        var messages = await Eventually.ValueAsync(
            token => Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, token),
            count => count == 1,
            TimeSpan.FromSeconds(5),
            "uma mensagem na fila de trabalho",
            cancellationToken);
        messages.Should().Be(1);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(0);
    }
}
