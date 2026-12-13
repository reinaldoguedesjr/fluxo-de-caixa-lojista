using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Management.Infrastructure.Messaging;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Publisher contra broker real: confirms, propriedades AMQP, devolução por routing key sem fila e reconexão.</summary>
[Collection("rabbitmq")]
public sealed class RabbitMqEventPublisherTests(RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 12, 13, 15, 0, 0, TimeSpan.Zero);

    private RabbitMqConnection _connection = null!;
    private RabbitMqEventPublisher _publisher = null!;

    public async ValueTask InitializeAsync()
    {
        await rabbit.Broker.ResetTopologyAsync(TestContext.Current.CancellationToken);
        var options = Options.Create(rabbit.Broker.CreateOptions("publisher-test", publishTimeout: TimeSpan.FromSeconds(5)));
        var metrics = new MessagingMetrics();
        _connection = new RabbitMqConnection(options, metrics, NullLogger<RabbitMqConnection>.Instance, TimeProvider.System);
        _publisher = new RabbitMqEventPublisher(_connection, options, metrics, NullLogger<RabbitMqEventPublisher>.Instance, TimeProvider.System);
    }

    public async ValueTask DisposeAsync()
    {
        await _publisher.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Publica_com_confirm_e_propriedades_amqp_completas()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var message = new OutboxMessage(1, Guid.CreateVersion7(), CashFlowTopology.EntryRecordedRoutingKey, """{"eventId":"abc"}""", "corr-77", OccurredAt, 1);

        await _publisher.PublishAsync(message, cancellationToken);

        var received = await rabbit.Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 10, cancellationToken);
        var delivered = received.Should().ContainSingle().Subject;
        delivered.RoutingKey.Should().Be("entry.recorded.v1");
        delivered.Body.Should().Be("""{"eventId":"abc"}""");
        delivered.Properties.MessageId.Should().Be(message.MessageId.ToString());
        delivered.Properties.Type.Should().Be("entry.recorded.v1");
        delivered.Properties.ContentType.Should().Be("application/json");
        delivered.Properties.ContentEncoding.Should().Be("utf-8");
        delivered.Properties.CorrelationId.Should().Be("corr-77");
        delivered.Properties.AppId.Should().Be("publisher-test");
        delivered.Properties.DeliveryMode.Should().Be(DeliveryModes.Persistent);
        delivered.Properties.Timestamp.UnixTime.Should().Be(OccurredAt.ToUnixTimeSeconds());
        _connection.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task Routing_key_sem_fila_e_devolvida_e_classificada_como_nao_roteavel()
    {
        var message = new OutboxMessage(2, Guid.CreateVersion7(), "entry.unknown.v9", "{}", null, OccurredAt, 1);

        var act = () => _publisher.PublishAsync(message, TestContext.Current.CancellationToken);

        var exception = (await act.Should().ThrowAsync<OutboxPublishException>()).Which;
        exception.Kind.Should().Be(PublishFailureKind.Unroutable);
        exception.PausesRelay.Should().BeFalse();
        exception.InnerException.Should().BeAssignableTo<RabbitMQ.Client.Exceptions.PublishException>().Which.IsReturn.Should().BeTrue();

        // O canal continua utilizável: a devolução não é erro de canal.
        await _publisher.PublishAsync(message with { MessageType = CashFlowTopology.EntryRecordedRoutingKey }, TestContext.Current.CancellationToken);
        (await rabbit.Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task Conexao_derrubada_pelo_broker_e_reaberta_na_publicacao_seguinte()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var message = new OutboxMessage(3, Guid.CreateVersion7(), CashFlowTopology.EntryRecordedRoutingKey, "{}", null, OccurredAt, 1);
        await _publisher.PublishAsync(message, cancellationToken);

        await rabbit.Broker.CloseAllConnectionsAsync("teste: queda forçada", cancellationToken);
        await Eventually.TrueAsync(_ => Task.FromResult(!_connection.IsOpen), TimeSpan.FromSeconds(5), "conexão marcada como fechada", cancellationToken);

        // Sem recuperação automática da biblioteca (D9), a primeira publicação após a queda falha como indisponível
        // ou já reconecta, dependendo de o canal ter percebido o fechamento; nos dois casos a seguinte funciona.
        try
        {
            await _publisher.PublishAsync(message with { Id = 4, MessageId = Guid.CreateVersion7() }, cancellationToken);
        }
        catch (OutboxPublishException exception)
        {
            exception.Kind.Should().Be(PublishFailureKind.Unavailable);
        }

        await _publisher.PublishAsync(message with { Id = 5, MessageId = Guid.CreateVersion7() }, cancellationToken);
        _connection.IsOpen.Should().BeTrue();
        (await rabbit.Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Com_broker_parado_falha_rapido_dentro_da_janela_de_backoff()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var message = new OutboxMessage(6, Guid.CreateVersion7(), CashFlowTopology.EntryRecordedRoutingKey, "{}", null, OccurredAt, 1);
        await rabbit.Broker.StopAppAsync(cancellationToken);
        try
        {
            var first = () => _publisher.PublishAsync(message, cancellationToken);
            (await first.Should().ThrowAsync<OutboxPublishException>()).Which.Kind.Should().Be(PublishFailureKind.Unavailable);

            var started = DateTime.UtcNow;
            var second = () => _publisher.PublishAsync(message, cancellationToken);
            var exception = (await second.Should().ThrowAsync<OutboxPublishException>()).Which;
            exception.InnerException.Should().BeOfType<BrokerUnavailableException>().Which.RetryAt.Should().BeAfter(started);
            (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(1), "dentro da janela de backoff não se bate no broker");
        }
        finally
        {
            await rabbit.Broker.StartAppAsync(cancellationToken);
        }

        await Eventually.TrueAsync(
            async token =>
            {
                try
                {
                    await _publisher.PublishAsync(message, token);
                    return true;
                }
                catch (OutboxPublishException)
                {
                    return false;
                }
            },
            TimeSpan.FromSeconds(20),
            "publicação após o broker voltar",
            cancellationToken);
    }
}
