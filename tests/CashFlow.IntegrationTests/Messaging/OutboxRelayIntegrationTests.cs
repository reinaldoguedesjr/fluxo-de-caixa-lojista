using System.Text.Json.Nodes;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Management.Infrastructure.Messaging;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.TestSupport;
using CashFlow.TestSupport.Postgres;
using CashFlow.TestSupport.RabbitMq;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Relay com Outbox e broker reais: caminho feliz, T11 (queda entre publish e marcação), T15 (fila cheia) e T19 (conexão bloqueada).</summary>
[Collection("rabbitmq")]
public sealed class OutboxRelayIntegrationTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private const string TestPolicy = "test-max-length-10";

    private IsolationScope _scope = null!;
    private RabbitMqConnection _connection = null!;
    private RabbitMqEventPublisher _publisher = null!;
    private OutboxStore _store = null!;
    private readonly OutboxRelayOptions _relayOptions = new() { BatchSize = 100, LeaseDuration = TimeSpan.FromSeconds(30) };

    private RabbitMqTestServer Broker => rabbit.Broker;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.DeletePolicyAsync(TestPolicy, cancellationToken);
        await Broker.ResetTopologyAsync(cancellationToken);
        _scope = await IsolationScope.CreateAsync(postgres.Server, cancellationToken);

        var options = Options.Create(Broker.CreateOptions("relay-test", publishTimeout: TimeSpan.FromSeconds(3)));
        var metrics = new MessagingMetrics();
        _connection = new RabbitMqConnection(options, metrics, NullLogger<RabbitMqConnection>.Instance, TimeProvider.System);
        _publisher = new RabbitMqEventPublisher(_connection, options, metrics, NullLogger<RabbitMqEventPublisher>.Instance, TimeProvider.System);
        _store = new OutboxStore(_scope.ManagementDataSource);
    }

    public async ValueTask DisposeAsync()
    {
        await Broker.DeletePolicyAsync(TestPolicy);
        await _publisher.DisposeAsync();
        await _connection.DisposeAsync();
        await _scope.DisposeAsync();
    }

    [Fact]
    public async Task Caminho_feliz_publica_tudo_pelos_canais_do_pool_e_marca_as_linhas()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var eventIds = await OutboxSeed.InsertAsync(_scope, 25, cancellationToken);

        var cycle = await CreateRelay(_publisher).RunCycleAsync(cancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 25, Published: 25, Unroutable: 0, PauseReason: null, Drain: false));
        var counts = await OutboxSeed.CountAsync(_scope, cancellationToken);
        counts.Should().Be(new OutboxCounts(Published: 25, Pending: 0, WithError: 0, MaxAttempts: 1));

        var received = await Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 100, cancellationToken);
        // Com vários canais em voo (ADR-0014) a ordem dentro do lote não é garantida; o conjunto é.
        received.Select(message => Guid.Parse(message.Properties.MessageId!)).Should().BeEquivalentTo(eventIds);
        received.Should().OnlyContain(message => message.Properties.CorrelationId!.StartsWith("corr-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T11_queda_entre_publish_e_marcacao_republica_e_o_consumidor_vera_duplicata_com_o_mesmo_id()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var eventId = (await OutboxSeed.InsertAsync(_scope, 1, cancellationToken)).Single();
        var faulty = new CrashAfterPublish(_publisher);
        var relay = CreateRelay(faulty);

        var first = await relay.RunCycleAsync(cancellationToken);
        var afterCrash = await OutboxSeed.CountAsync(_scope, cancellationToken);
        var second = await relay.RunCycleAsync(cancellationToken);

        first.PauseReason.Should().Be(PublishFailureKind.Unavailable);
        afterCrash.Should().Be(new OutboxCounts(Published: 0, Pending: 1, WithError: 1, MaxAttempts: 1));
        second.Published.Should().Be(1);
        (await OutboxSeed.CountAsync(_scope, cancellationToken)).Should().Be(new OutboxCounts(Published: 1, Pending: 0, WithError: 0, MaxAttempts: 2));

        var received = await Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 10, cancellationToken);
        received.Should().HaveCount(2, "a mensagem saiu duas vezes; a inbox do consumidor absorve pela igualdade do MessageId");
        received.Should().OnlyContain(message => message.Properties.MessageId == eventId.ToString());
    }

    [Fact]
    public async Task T15_fila_cheia_gera_nack_pausa_o_relay_e_as_pendentes_saem_quando_a_fila_esvazia()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.PutPolicyAsync(TestPolicy, "^consolidation\\.entry-recorded$", priority: 20, new JsonObject
        {
            ["delivery-limit"] = 10,
            ["dead-letter-exchange"] = CashFlowTopology.DeadLetterExchange,
            ["dead-letter-routing-key"] = CashFlowTopology.EntryRecordedDeadLetterQueue,
            ["dead-letter-strategy"] = "at-least-once",
            ["overflow"] = "reject-publish",
            ["max-length"] = 10,
        }, cancellationToken);
        await OutboxSeed.InsertAsync(_scope, 20, cancellationToken);
        var relay = CreateRelay(_publisher);

        var full = await relay.RunCycleAsync(cancellationToken);

        // Quorum queues aplicam o limite de forma aproximada e, com 8 canais em voo (ADR-0014), várias publicações já
        // enviadas são aceitas antes de o primeiro nack chegar: observam-se de 10 a 19 aceitas.
        full.PauseReason.Should().Be(PublishFailureKind.Rejected);
        full.Published.Should().BeInRange(10, 19);
        var counts = await OutboxSeed.CountAsync(_scope, cancellationToken);
        counts.Published.Should().Be(full.Published);
        counts.Pending.Should().Be(20 - full.Published);
        // Com até 8 canais em voo, mais de uma mensagem pode ser recusada no mesmo lote; cada uma registra o próprio erro
        // e as não tentadas voltam às pendentes sem erro e sem contar tentativa.
        counts.WithError.Should().BeInRange(1, 8, "só as recusadas registram erro; as demais foram devolvidas sem tentativa");
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be((uint)full.Published);

        // A fila esvazia (como se o Worker voltasse) e a policy de teste cai: a passada seguinte termina o trabalho.
        await Broker.DeletePolicyAsync(TestPolicy, cancellationToken);
        (await Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 20, cancellationToken)).Should().HaveCount(full.Published);
        var resumed = await relay.RunCycleAsync(cancellationToken);

        resumed.Paused.Should().BeFalse();
        resumed.Published.Should().Be(20 - full.Published);
        (await OutboxSeed.CountAsync(_scope, cancellationToken)).Should().Be(new OutboxCounts(Published: 20, Pending: 0, WithError: 0, MaxAttempts: 2));
    }

    [Fact]
    public async Task T19_conexao_bloqueada_pelo_broker_pausa_sem_tentativas_e_tudo_sai_apos_o_desbloqueio()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 30, cancellationToken);
        var relay = CreateRelay(_publisher);
        var status = new OutboxRelayStatus();
        var options = Options.Create(new OutboxRelayOptions
        {
            BatchSize = 100,
            PollingInterval = TimeSpan.FromMilliseconds(100),
            PauseInitialDelay = TimeSpan.FromMilliseconds(200),
            PauseMaxDelay = TimeSpan.FromSeconds(1),
        });
        using var signal = new OutboxSignal();
        using var worker = new OutboxRelayWorker(relay, signal, status, options, new MessagingMetrics(), TimeProvider.System, NullLogger<OutboxRelayWorker>.Instance);

        await Broker.TriggerMemoryAlarmAsync(cancellationToken);
        try
        {
            await worker.StartAsync(cancellationToken);

            // A conexão abre já sob alarme: o broker aceita o handshake, mas para de ler o socket antes do channel.open,
            // e o connection.blocked chega em paralelo. Quem detecta é o timeout de publicação (10 s), classificado
            // como Blocked porque a conexão já está marcada; por isso a espera é maior que o PublishTimeout.
            await Eventually.TrueAsync(_ => Task.FromResult(status.IsPaused), TimeSpan.FromSeconds(30), "relay em pausa por bloqueio", cancellationToken);
            status.PauseReason.Should().Be("Blocked");

            // Durante o bloqueio nenhuma mensagem é confirmada e cada linha foi tentada no máximo uma vez.
            var pausedAt = DateTime.UtcNow;
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            var duringBlock = await OutboxSeed.CountAsync(_scope, cancellationToken);
            duringBlock.Published.Should().Be(0);
            duringBlock.Pending.Should().Be(30);
            duringBlock.MaxAttempts.Should().BeLessThanOrEqualTo(1, "sem tentativas inúteis enquanto bloqueado");
            status.IsPaused.Should().BeTrue();
            (DateTime.UtcNow - pausedAt).Should().BeGreaterThan(TimeSpan.FromSeconds(1));
        }
        finally
        {
            await Broker.ClearMemoryAlarmAsync(cancellationToken);
        }

        await Eventually.ValueAsync(
            token => OutboxSeed.CountAsync(_scope, token),
            counts => counts.Published == 30,
            TimeSpan.FromSeconds(30),
            "30 mensagens publicadas após o desbloqueio",
            cancellationToken);
        await worker.StopAsync(cancellationToken);

        status.IsPaused.Should().BeFalse();

        // As publicações que esperavam confirm durante o bloqueio podem ter sido entregues após o desbloqueio: no máximo
        // um duplicado por canal em voo (8, ADR-0014), com o mesmo MessageId, que a inbox do consumidor absorve (proposta §9.1).
        var received = await Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 40, cancellationToken);
        received.Count.Should().BeInRange(30, 38);
        received.Select(message => message.Properties.MessageId).Distinct().Should().HaveCount(30);
    }

    private OutboxRelay CreateRelay(IOutboxPublisher publisher) =>
        new(_store, publisher, Options.Create(_relayOptions), NullLogger<OutboxRelay>.Instance);

    /// <summary>Simula o processo caindo depois do confirm e antes de marcar <c>published_at</c>: publica de verdade e lança.</summary>
    private sealed class CrashAfterPublish(IOutboxPublisher inner) : IOutboxPublisher
    {
        private bool _crashed;

        public bool IsBlocked => inner.IsBlocked;

        public int MaxConcurrentPublishes => 1;

        public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
        {
            await inner.PublishAsync(message, cancellationToken);
            if (!_crashed)
            {
                _crashed = true;
                throw new OutboxPublishException(PublishFailureKind.Unavailable, "processo caiu após o confirm");
            }
        }
    }
}
