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
/// T7 e T17: o PostgreSQL da consolidação realmente para e volta. Usa um container próprio, com porta fixa no host,
/// porque o compartilhado pela suíte não pode ser parado; por isso é o teste mais lento da suíte.
/// </summary>
[Collection("rabbitmq")]
public sealed class ConsumerDatabaseOutageTests(RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 12);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);

    private PostgresTestServer _database = null!;
    private IsolationScope _scope = null!;
    private readonly List<ConsolidationWorkerFactory> _workers = [];

    private RabbitMqTestServer Broker => rabbit.Broker;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Broker.ResetTopologyAsync(cancellationToken);
        _database = new PostgresTestServer(PostgresTestServer.FreeHostPort());
        await _database.StartAsync(cancellationToken);
        _scope = await IsolationScope.CreateAsync(_database, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var worker in _workers)
        {
            await worker.DisposeAsync();
        }

        // O banco pode ter ficado parado se o teste falhou no meio; sem ele o escopo não consegue remover os bancos.
        await _database.StartAsync();
        await _scope.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task T7_banco_parado_pausa_o_consumo_acumula_na_fila_e_tudo_e_aplicado_quando_ele_volta()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (worker, client) = StartWorker("worker-t7");
        var status = Status(worker);
        var before = Enumerable.Range(1, 20).Select(i => TestEvents.Credit(Day, i)).ToList();
        var during = Enumerable.Range(1, 30).Select(i => TestEvents.Debit(Day, i)).ToList();

        await Broker.PublishAsync(before, cancellationToken);
        await Eventually.TrueAsync(_ => Task.FromResult(status.Applied == 20), Soon, "20 lançamentos aplicados com o banco de pé", cancellationToken);

        await _database.StopAsync(cancellationToken);
        await Broker.PublishAsync(during, cancellationToken);

        await Eventually.TrueAsync(_ => Task.FromResult(status.State == ConsumerState.Paused), Soon, "consumo pausado por banco fora", cancellationToken);
        var ready = await Eventually.ValueAsync(
            token => Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, token),
            count => count == 30,
            Soon,
            "as 30 mensagens de volta à fila, prontas",
            cancellationToken);
        ready.Should().Be(30);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(0, "banco fora nunca manda à DLQ");
        (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var health = await ConsolidationState.HealthAsync(client, cancellationToken);
        ConsolidationState.Check(health, "consumer")["status"]!.GetValue<string>().Should().Be("Unhealthy");
        ConsolidationState.Check(health, "postgres")["status"]!.GetValue<string>().Should().Be("Unhealthy");
        var pausesWhileDown = status.Pauses;
        pausesWhileDown.Should().BeGreaterThanOrEqualTo(1);
        status.Poison.Should().Be(0);

        await _database.StartAsync(cancellationToken);

        var day = await Eventually.ValueAsync(
            token => ConsolidationState.DayAsync(_scope, Day, token),
            day => day?.EntriesCount == 50,
            TimeSpan.FromSeconds(60),
            "os 50 lançamentos consolidados após o banco voltar",
            cancellationToken);
        day!.TotalCredits.Should().Be(before.Sum(integrationEvent => integrationEvent.Amount));
        day.TotalDebits.Should().Be(during.Sum(integrationEvent => integrationEvent.Amount));
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(50);
        await Eventually.TrueAsync(_ => Task.FromResult(status.State == ConsumerState.Consuming), Soon, "consumo retomado", cancellationToken);
        status.Pauses.Should().Be(pausesWhileDown, "nenhuma pausa nova depois que o banco voltou");
        status.Applied.Should().Be(50);
        await Eventually.TrueAsync(
            async token => (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), token)).StatusCode == HttpStatusCode.OK,
            Soon,
            "prontidão restabelecida",
            cancellationToken);
    }

    [Fact]
    public async Task T17_dois_workers_pausam_e_retomam_juntos_sem_duplicar_lancamentos()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new[] { new ConsumerFaults { HandlerDelay = TimeSpan.FromMilliseconds(100) }, new ConsumerFaults { HandlerDelay = TimeSpan.FromMilliseconds(100) } };
        var (first, _) = StartWorker("worker-t17-a", faults[0]);
        var (second, _) = StartWorker("worker-t17-b", faults[1]);
        var statuses = new[] { Status(first), Status(second) };
        await Eventually.TrueAsync(_ => Task.FromResult(statuses.All(status => status.State == ConsumerState.Consuming)), Soon, "dois consumidores abertos", cancellationToken);
        var events = Enumerable.Range(1, 60).Select(i => TestEvents.Credit(Day, i)).ToList();

        await _database.StopAsync(cancellationToken);
        await Broker.PublishAsync(events, cancellationToken);

        await Eventually.TrueAsync(_ => Task.FromResult(statuses.All(status => status.State == ConsumerState.Paused)), Soon, "os dois consumidores pausados", cancellationToken);
        (await Eventually.ValueAsync(
            token => Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, token),
            count => count == 60,
            Soon,
            "as 60 mensagens de volta à fila",
            cancellationToken)).Should().Be(60);

        await _database.StartAsync(cancellationToken);

        var day = await Eventually.ValueAsync(
            token => ConsolidationState.DayAsync(_scope, Day, token),
            day => day?.EntriesCount == 60,
            TimeSpan.FromSeconds(60),
            "60 lançamentos consolidados após o banco voltar",
            cancellationToken);
        day!.TotalCredits.Should().Be(events.Sum(integrationEvent => integrationEvent.Amount));
        (await ConsolidationState.ProcessedMessagesAsync(_scope, cancellationToken)).Should().Be(60);
        await Eventually.TrueAsync(_ => Task.FromResult(statuses.All(status => status.State == ConsumerState.Consuming)), Soon, "os dois consumidores retomados", cancellationToken);
        statuses.Sum(status => status.Applied).Should().Be(60);
        statuses.Should().OnlyContain(status => status.Pauses >= 1 && status.Poison == 0);
        (await Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken)).Should().Be(0);
    }

    private (ConsolidationWorkerFactory Worker, HttpClient Client) StartWorker(string name, ConsumerFaults? faults = null)
    {
        var worker = new ConsolidationWorkerFactory(
            _scope.ConsolidationConnectionString,
            Broker.CreateOptions(name),
            configureServices: faults is null ? null : faults.Install);
        _workers.Add(worker);
        return (worker, worker.StartAsync());
    }

    private static ConsumerStatus Status(ConsolidationWorkerFactory worker) => worker.Services.GetRequiredService<ConsumerStatus>();
}
