using System.Net;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Consolidation.Infrastructure.Messaging;
using CashFlow.TestSupport;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;
using CashFlow.TestSupport.RabbitMq;
using Microsoft.Extensions.DependencyInjection;

namespace CashFlow.IntegrationTests.Consolidation;

/// <summary>
/// O Worker real, hospedado em processo, contra broker e banco reais: cenários T1 a T5, T10, T12, T16 e T20 da
/// proposta de mensageria. Falhas de infraestrutura são injetadas na fronteira do repositório (<see cref="ConsumerFaults"/>);
/// a queda real do PostgreSQL fica em <see cref="ConsumerDatabaseOutageTests"/>.
/// </summary>
[Collection("rabbitmq")]
public sealed class EntryRecordedConsumerTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 12);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(20);

    private IsolationScope _scope = null!;
    private readonly List<ConsolidationWorkerFactory> _workers = [];

    private RabbitMqTestServer Broker => rabbit.Broker;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.ResetTopologyAsync(cancellationToken);
        _scope = await IsolationScope.CreateAsync(postgres.Server, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.DisposeAsync();
        }

        await _scope.DisposeAsync();
    }

    [Fact]
    public async Task T1_eventos_publicados_viram_saldo_do_dia_e_o_worker_fica_pronto()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (worker, client) = StartWorker("worker-t1");

        await Broker.PublishAsync([TestEvents.Credit(Day, 1000m), TestEvents.Debit(Day, 300m), TestEvents.Debit(Day, 0.01m)], cancellationToken);

        var day = await Eventually.ValueAsync(
            token => ConsolidationState.DayAsync(_scope, Day, token),
            day => day?.EntriesCount == 3,
            Soon,
            "três lançamentos consolidados",
            cancellationToken);
        day!.TotalCredits.Should().Be(1000m);
        day.TotalDebits.Should().Be(300.01m);
        day.NetAmount.Should().Be(699.99m);
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(3);

        var status = Status(worker);
        status.State.Should().Be(ConsumerState.Consuming);
        status.Applied.Should().Be(3);
        status.Duplicates.Should().Be(0);
        status.Poison.Should().Be(0);
        status.ChannelFailures.Should().Be(0);

        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        var health = await ConsolidationState.HealthAsync(client, cancellationToken);
        health["status"]!.GetValue<string>().Should().Be("Healthy");
        ConsolidationState.Check(health, "consumer")["data"]!["applied"]!.GetValue<long>().Should().Be(3);
        ConsolidationState.Check(health, "dlq")["status"]!.GetValue<string>().Should().Be("Healthy");
        ConsolidationState.Check(health, "postgres")["status"]!.GetValue<string>().Should().Be("Healthy");
    }

    [Fact]
    public async Task T2_T3_mensagem_repetida_e_lancamento_republicado_contam_uma_vez_so()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (worker, _) = StartWorker("worker-t2");
        var original = TestEvents.Credit(Day, 250m);
        var republished = original with { EventId = Guid.CreateVersion7(), OccurredAt = DateTimeOffset.UtcNow };

        await Broker.PublishAsync([original, original, republished], cancellationToken);

        var status = Status(worker);
        await Eventually.TrueAsync(_ => Task.FromResult(status.Applied + status.Duplicates == 3), Soon, "três entregas com desfecho", cancellationToken);
        status.Applied.Should().Be(1);
        status.Duplicates.Should().Be(2, "a reentrega do broker e a republicação pela Outbox são absorvidas pela inbox");

        var day = await ConsolidationState.DayAsync(_scope, Day, cancellationToken);
        day!.TotalCredits.Should().Be(250m);
        day.EntriesCount.Should().Be(1);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be(0, "duplicatas são confirmadas, não devolvidas");
    }

    [Fact]
    public async Task T4_falha_transitoria_e_repetida_em_processo_sem_pausar_o_consumo()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new ConsumerFaults { TransientFailuresRemaining = 2 };
        var (worker, _) = StartWorker("worker-t4", faults);

        await Broker.PublishAsync(TestEvents.Credit(Day, 10m), cancellationToken);

        var status = Status(worker);
        await Eventually.TrueAsync(_ => Task.FromResult(status.Applied == 1), Soon, "mensagem aplicada após as repetições", cancellationToken);
        status.Retries.Should().Be(2);
        status.Pauses.Should().Be(0);
        status.Requeued.Should().Be(0);
        faults.RepositoryCalls.Should().Be(3);
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task T5_mensagens_invalidas_vao_para_a_dlq_e_a_fila_continua()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (worker, client) = StartWorker("worker-t5");
        var valid = TestEvents.Credit(Day, 42m);
        var negative = TestEvents.EntryRecorded(Day, "Credit", -5m);
        var unknownType = TestEvents.EntryRecorded(Day, "Transfer", 5m);

        await Broker.PublishRawAsync(TestEvents.Properties(Guid.CreateVersion7(), type: "entry.recorded.v2"), TestEvents.Body(valid), cancellationToken);
        await Broker.PublishRawAsync(TestEvents.Properties(Guid.CreateVersion7()), TestEvents.Body("{ isso não é json"), cancellationToken);
        await Broker.PublishRawAsync(TestEvents.Properties(Guid.CreateVersion7()), TestEvents.Body(valid), cancellationToken);
        await Broker.PublishRawAsync(TestEvents.Properties(messageId: null), TestEvents.Body(valid), cancellationToken);
        await Broker.PublishAsync([negative, unknownType, valid], cancellationToken);

        var deadLetters = await Eventually.ValueAsync(
            token => Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, token),
            count => count == 6,
            Soon,
            "seis mensagens inválidas na DLQ",
            cancellationToken);
        deadLetters.Should().Be(6);
        var status = Status(worker);
        await Eventually.TrueAsync(_ => Task.FromResult(status.Applied == 1), Soon, "a mensagem válida foi aplicada mesmo cercada de inválidas", cancellationToken);
        status.Poison.Should().Be(6);
        status.State.Should().Be(ConsumerState.Consuming);
        status.Pauses.Should().Be(0, "mensagem inválida não é falha de infraestrutura");

        var dead = await Broker.DrainAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, 10, cancellationToken);
        dead.Should().HaveCount(6);
        dead.Should().OnlyContain(message => ConsolidationState.Header(message, "x-first-death-reason") == "rejected", "nack sem requeue, não estouro do delivery-limit");
        dead.Should().OnlyContain(message => ConsolidationState.Header(message, "x-first-death-queue") == CashFlowTopology.EntryRecordedQueue);
        dead.Should().OnlyContain(message => message.RoutingKey == CashFlowTopology.EntryRecordedDeadLetterQueue, "a policy reescreve a routing key");

        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(1);
        var health = await ConsolidationState.HealthAsync(client, cancellationToken);
        ConsolidationState.Check(health, "dlq")["status"]!.GetValue<string>().Should().Be("Healthy", "a DLQ foi drenada pelo teste");
    }

    [Fact]
    public async Task T16_banco_fora_dispara_uma_unica_pausa_devolve_as_mensagens_e_retoma_quando_o_probe_passa()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new ConsumerFaults { DatabaseDown = true, HandlerDelay = TimeSpan.FromMilliseconds(150) };
        var (worker, client) = StartWorker("worker-t16", faults);
        var status = Status(worker);
        await Eventually.TrueAsync(_ => Task.FromResult(status.State == ConsumerState.Consuming), Soon, "consumidor aberto", cancellationToken);
        var events = Enumerable.Range(1, 40).Select(i => TestEvents.Credit(Day, i)).ToList();

        await Broker.PublishAsync(events, cancellationToken);

        await Eventually.TrueAsync(_ => Task.FromResult(status.State == ConsumerState.Paused), Soon, "consumo pausado", cancellationToken);
        var ready = await Eventually.ValueAsync(
            token => Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, token),
            count => count == 40,
            Soon,
            "as 40 mensagens de volta à fila, prontas",
            cancellationToken);
        ready.Should().Be(40, "nada foi perdido nem confirmado sem aplicar");
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(0, "falha de infraestrutura nunca vai à DLQ");
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var health = await ConsolidationState.HealthAsync(client, cancellationToken);
        ConsolidationState.Check(health, "consumer")["status"]!.GetValue<string>().Should().Be("Unhealthy");
        ConsolidationState.Check(health, "consumer")["data"]!["pauseReason"]!.GetValue<string>().Should().StartWith("InfrastructureDown");
        status.Pauses.Should().Be(1, "quatro handlers falharam ao mesmo tempo, mas o circuito dispara uma vez (Trip idempotente)");
        status.Requeued.Should().BeGreaterThanOrEqualTo(4);
        faults.RepositoryCalls.Should().BeLessThanOrEqualTo(16, "no máximo o prefetch chega aos handlers antes da pausa");

        faults.DatabaseDown = false;

        var day = await Eventually.ValueAsync(
            token => ConsolidationState.DayAsync(_scope, Day, token),
            day => day?.EntriesCount == 40,
            Soon,
            "as 40 mensagens aplicadas após a retomada",
            cancellationToken);
        day!.TotalCredits.Should().Be(events.Sum(integrationEvent => integrationEvent.Amount));
        await Eventually.TrueAsync(_ => Task.FromResult(status.State == ConsumerState.Consuming), Soon, "consumo retomado", cancellationToken);
        status.Pauses.Should().Be(1);
        status.Applied.Should().Be(40);
        status.Duplicates.Should().Be(0, "o nack com requeue devolveu as mensagens antes de qualquer commit");
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task T10_conexao_derrubada_no_meio_do_processamento_nao_perde_nem_duplica_lancamentos()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new ConsumerFaults { HandlerDelay = TimeSpan.FromMilliseconds(40) };
        var (worker, _) = StartWorker("worker-t10", faults);
        var status = Status(worker);
        var events = Enumerable.Range(1, 200).Select(i => TestEvents.Credit(Day, i)).ToList();

        await Broker.PublishAsync(events, cancellationToken);
        await Eventually.TrueAsync(_ => Task.FromResult(status.Applied >= 20), Soon, "processamento em andamento", cancellationToken);
        await Broker.CloseAllConnectionsAsync("teste T10: queda da conexão com handlers em voo", cancellationToken);

        var day = await Eventually.ValueAsync(
            token => ConsolidationState.DayAsync(_scope, Day, token),
            day => day?.EntriesCount == 200,
            TimeSpan.FromSeconds(60),
            "200 lançamentos consolidados após a reconexão",
            cancellationToken);
        day!.TotalCredits.Should().Be(events.Sum(integrationEvent => integrationEvent.Amount), "nenhum lançamento perdido ou contado duas vezes");
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(200);
        await Eventually.TrueAsync(
            token => Task.FromResult(status.State == ConsumerState.Consuming),
            Soon,
            "consumidor reaberto após a queda",
            cancellationToken);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be(0);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(0);
        status.Applied.Should().Be(200);
        status.Duplicates.Should().BeGreaterThanOrEqualTo(status.ChannelFailures, "cada ack perdido na queda virou uma reentrega absorvida pela inbox");
        status.Poison.Should().Be(0);
    }

    [Fact]
    public async Task T12_dois_workers_dividem_a_fila_e_o_saldo_de_cada_dia_fecha_exato()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (first, _) = StartWorker("worker-t12-a");
        var (second, _) = StartWorker("worker-t12-b");
        var events = Enumerable.Range(0, 1000)
            .Select(i => TestEvents.EntryRecorded(Day.AddDays(i % 10), i % 3 == 0 ? "Debit" : "Credit", 1m + (i % 97)))
            .ToList();

        await Broker.PublishAsync(events, cancellationToken);

        var days = await Eventually.ValueAsync(
            token => ConsolidationState.DaysAsync(_scope, token),
            days => days.Sum(day => day.EntriesCount) == 1000,
            TimeSpan.FromSeconds(60),
            "1000 lançamentos consolidados em 10 dias",
            cancellationToken);
        days.Should().HaveCount(10);
        foreach (var day in days)
        {
            var expected = events.Where(integrationEvent => integrationEvent.EntryDate == day.Date).ToList();
            day.EntriesCount.Should().Be(expected.Count);
            day.TotalCredits.Should().Be(expected.Where(integrationEvent => integrationEvent.Type == "Credit").Sum(integrationEvent => integrationEvent.Amount));
            day.TotalDebits.Should().Be(expected.Where(integrationEvent => integrationEvent.Type == "Debit").Sum(integrationEvent => integrationEvent.Amount));
        }

        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(1000);
        var statuses = new[] { Status(first), Status(second) };
        statuses.Sum(status => status.Applied).Should().Be(1000);
        statuses.Should().OnlyContain(status => status.Applied > 0, "o broker reparte a fila entre os consumidores");
        statuses.Sum(status => status.Duplicates + status.Poison + status.Requeued + status.Pauses).Should().Be(0);
    }

    [Fact]
    public async Task T20_cinco_mil_mensagens_com_dez_por_cento_invalidas_terminam_com_a_contagem_exata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        // Cada mensagem inválida gera um log de erro com stack trace; 500 deles só poluiriam a saída do teste.
        var (worker, _) = StartWorker("worker-t20", extraSettings: new Dictionary<string, string?>
        {
            ["Serilog:MinimumLevel:Override:CashFlow.Consolidation.Infrastructure.Messaging.EntryRecordedConsumer"] = "Fatal",
        });
        var events = Enumerable.Range(0, 5000)
            .Select(i => i % 10 == 9
                ? TestEvents.EntryRecorded(Day.AddDays(i % 7), i % 2 == 0 ? "Transfer" : "Credit", i % 2 == 0 ? 1m : -1m)
                : TestEvents.EntryRecorded(Day.AddDays(i % 7), i % 4 == 0 ? "Debit" : "Credit", 0.01m * (1 + (i % 500))))
            .ToList();
        var valid = events.Where((_, i) => i % 10 != 9).ToList();

        await Broker.PublishAsync(events, cancellationToken);

        var status = Status(worker);
        await Eventually.TrueAsync(
            _ => Task.FromResult(status.Applied + status.Poison == 5000),
            TimeSpan.FromSeconds(120),
            "5000 entregas com desfecho",
            cancellationToken);
        status.Applied.Should().Be(4500);
        status.Poison.Should().Be(500);
        status.Duplicates.Should().Be(0);
        status.Requeued.Should().Be(0);
        status.Pauses.Should().Be(0);
        status.ChannelFailures.Should().Be(0);
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(4500);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(500);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be(0);

        var days = await ConsolidationState.DaysAsync(_scope, cancellationToken);
        days.Should().HaveCount(7);
        days.Sum(day => day.TotalCredits).Should().Be(valid.Where(integrationEvent => integrationEvent.Type == "Credit").Sum(integrationEvent => integrationEvent.Amount));
        days.Sum(day => day.TotalDebits).Should().Be(valid.Where(integrationEvent => integrationEvent.Type == "Debit").Sum(integrationEvent => integrationEvent.Amount));
    }

    private (ConsolidationWorkerFactory Worker, HttpClient Client) StartWorker(string name, ConsumerFaults? faults = null, IReadOnlyDictionary<string, string?>? extraSettings = null)
    {
        var worker = new ConsolidationWorkerFactory(
            _scope.ConsolidationConnectionString,
            Broker.CreateOptions(name),
            extraSettings,
            configureServices: faults is null ? null : faults.Install);
        _workers.Add(worker);
        return (worker, worker.StartAsync());
    }

    private static ConsumerStatus Status(ConsolidationWorkerFactory worker) => worker.Services.GetRequiredService<ConsumerStatus>();
}
