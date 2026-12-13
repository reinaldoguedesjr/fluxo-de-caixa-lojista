using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.IntegrationTests.Consolidation;
using CashFlow.TestSupport;
using CashFlow.TestSupport.RabbitMq;
using RabbitMQ.Client;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>
/// T6, decisão D1: uma mensagem devolvida à fila repetidas vezes acaba na DLQ pelo <c>delivery-limit</c> da policy,
/// sem o consumidor precisar contar tentativas. Exercitado com um consumidor cru que só faz nack com requeue, porque
/// o Worker real nunca devolve uma mensagem por culpa dela: isto é a rede de segurança para um bug ou um laço
/// infraestrutura-fora-volta-fora.
/// </summary>
[Collection("rabbitmq")]
public sealed class DeliveryLimitTests(RabbitMqContainerFixture rabbit)
{
    private RabbitMqTestServer Broker => rabbit.Broker;

    [Fact]
    public async Task T6_mensagem_devolvida_dez_vezes_vai_para_a_dlq_com_motivo_delivery_limit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.ResetTopologyAsync(cancellationToken);
        var integrationEvent = TestEvents.Credit(new DateOnly(2026, 12, 12), 10m);
        await Broker.PublishAsync(integrationEvent, cancellationToken);

        await using var connection = await Broker.ConnectAsync("delivery-limit-test", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        var deliveries = new List<long>();
        while (deliveries.Count < 50)
        {
            var delivery = await channel.BasicGetAsync(CashFlowTopology.EntryRecordedQueue, autoAck: false, cancellationToken);
            if (delivery is null)
            {
                break;
            }

            deliveries.Add(DeliveryCount(delivery.BasicProperties));
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, cancellationToken);
        }

        deliveries.Should().HaveCount(11, "a primeira entrega mais dez reentregas; na décima primeira o broker descarta em vez de reentregar");
        deliveries.Should().BeInAscendingOrder().And.StartWith(0L).And.EndWith(10L, "x-delivery-count conta as reentregas");

        var dead = await Eventually.ValueAsync(
            token => Broker.DrainAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, 5, token),
            messages => messages.Count == 1,
            TimeSpan.FromSeconds(10),
            "a mensagem na DLQ",
            cancellationToken);
        var message = dead.Single();
        message.Properties.MessageId.Should().Be(integrationEvent.EventId.ToString(), "a mensagem original, com propriedades intactas");
        ConsolidationState.Header(message, "x-first-death-reason").Should().Be("delivery_limit");
        ConsolidationState.Header(message, "x-first-death-queue").Should().Be(CashFlowTopology.EntryRecordedQueue);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be(0);
    }

    private static long DeliveryCount(IReadOnlyBasicProperties properties) =>
        properties.Headers is { } headers && headers.TryGetValue("x-delivery-count", out var value) && value is long count ? count : 0;
}
