using System.Net;
using System.Text.Json.Nodes;
using CashFlow.TestSupport;

namespace CashFlow.EndToEndTests;

/// <summary>
/// Critérios de aceite do SDD §9 exercitados de ponta a ponta, pelo caminho de produção: POST na gestão, Outbox, broker,
/// Worker, GET na consolidação. CA-07 e CA-08 são os dois requisitos não funcionais do enunciado: a gestão não depende
/// da consolidação nem do broker, e nada se perde quando eles voltam.
/// </summary>
[Collection("system")]
public sealed class CashFlowAcceptanceTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    // Datas passadas e fixas: a gestão recusa datas futuras e os saldos não dependem do dia em que o teste roda.
    private static readonly DateOnly Day = new(2026, 12, 7);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(20);

    private CashFlowSystem _system = null!;

    public async ValueTask InitializeAsync() =>
        _system = await CashFlowSystem.StartAsync(postgres.Server, rabbit.Broker, startWorker: true, TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await _system.DisposeAsync();

    [Fact]
    public async Task CA03_credito_e_debito_no_mesmo_dia_aparecem_no_saldo_em_ate_dois_segundos()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await _system.RecordAcceptedAsync("Credit", 1000m, Day, cancellationToken);
        await _system.RecordAcceptedAsync("Debit", 300m, Day, cancellationToken);
        var accepted = DateTimeOffset.UtcNow;

        var balance = await Eventually.ValueAsync(
            token => _system.DailyBalanceAsync(Day, token),
            balance => balance["entriesCount"]!.GetValue<int>() == 2,
            Soon,
            "dois lançamentos consolidados",
            cancellationToken);
        var latency = DateTimeOffset.UtcNow - accepted;

        balance["netAmount"]!.GetValue<decimal>().Should().Be(700m);
        balance["totalCredits"]!.GetValue<decimal>().Should().Be(1000m);
        balance["totalDebits"]!.GetValue<decimal>().Should().Be(300m);
        balance["closingBalance"]!.GetValue<decimal>().Should().Be(700m);
        balance["consolidatedAt"]!.GetValue<DateTimeOffset>().Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        latency.Should().BeLessThan(TimeSpan.FromSeconds(2), "CA-03: consolidação em até 2 s em operação normal");
    }

    [Fact]
    public async Task CA04_dia_com_mais_debitos_que_creditos_tem_saldo_negativo()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await _system.RecordAcceptedAsync("Credit", 100m, Day, cancellationToken);
        await _system.RecordAcceptedAsync("Debit", 250.50m, Day, cancellationToken);
        await _system.RecordAcceptedAsync("Debit", 0.49m, Day, cancellationToken);

        var balance = await Eventually.ValueAsync(
            token => _system.DailyBalanceAsync(Day, token),
            balance => balance["entriesCount"]!.GetValue<int>() == 3,
            Soon,
            "três lançamentos consolidados",
            cancellationToken);

        balance["netAmount"]!.GetValue<decimal>().Should().Be(-150.99m);
        balance["closingBalance"]!.GetValue<decimal>().Should().Be(-150.99m);
    }

    [Fact]
    public async Task CA05_lancamento_retroativo_atualiza_o_dia_certo_e_o_acumulado_dos_dias_seguintes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var from = Day.AddDays(-3);
        await _system.RecordAcceptedAsync("Credit", 500m, Day.AddDays(-2), cancellationToken);
        await _system.RecordAcceptedAsync("Debit", 200m, Day, cancellationToken);
        await Eventually.ValueAsync(
            token => _system.DailyBalancesAsync(from, Day, token),
            items => items.Sum(item => item!["entriesCount"]!.GetValue<int>()) == 2,
            Soon,
            "dois lançamentos consolidados",
            cancellationToken);
        var before = await _system.DailyBalancesAsync(from, Day, cancellationToken);
        Closing(before).Should().Equal(0m, 500m, 500m, 300m);

        await _system.RecordAcceptedAsync("Debit", 50m, from, cancellationToken);

        var after = await Eventually.ValueAsync(
            token => _system.DailyBalancesAsync(from, Day, token),
            items => items.Sum(item => item!["entriesCount"]!.GetValue<int>()) == 3,
            Soon,
            "lançamento retroativo consolidado",
            cancellationToken);
        after.Should().HaveCount(4, "o período inclui os dias sem lançamentos");
        after[0]!["netAmount"]!.GetValue<decimal>().Should().Be(-50m, "o dia retroativo recebeu o débito");
        // Todos os dias posteriores refletem a mudança.
        Closing(after).Should().Equal(-50m, 450m, 450m, 250m);
        (await _system.DailyBalanceAsync(Day, cancellationToken))["closingBalance"]!.GetValue<decimal>().Should().Be(250m);
    }

    [Fact]
    public async Task CA07_com_o_worker_parado_a_gestao_aceita_lancamentos_e_ao_religar_tudo_e_consolidado_uma_vez()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _system.RecordAcceptedAsync("Credit", 10m, Day, cancellationToken);
        await Eventually.ValueAsync(token => _system.DailyBalanceAsync(Day, token), balance => balance["entriesCount"]!.GetValue<int>() == 1, Soon, "primeiro lançamento consolidado", cancellationToken);

        await _system.StopWorkerAsync();

        for (var i = 1; i <= 40; i++)
        {
            await _system.RecordAcceptedAsync(i % 4 == 0 ? "Debit" : "Credit", i, Day, cancellationToken);
        }

        (await _system.Management.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK, "a gestão não depende do Worker");
        var pending = await Eventually.ValueAsync(
            token => rabbit.Broker.GetMessageCountAsync("consolidation.entry-recorded", token),
            count => count == 40,
            Soon,
            "40 eventos aguardando na fila",
            cancellationToken);
        pending.Should().Be(40);
        (await _system.DailyBalanceAsync(Day, cancellationToken))["entriesCount"]!.GetValue<int>().Should().Be(1, "a consulta responde o último saldo conhecido");

        _system.StartWorker();

        var balance = await Eventually.ValueAsync(
            token => _system.DailyBalanceAsync(Day, token),
            balance => balance["entriesCount"]!.GetValue<int>() == 41,
            TimeSpan.FromSeconds(30),
            "41 lançamentos consolidados após religar o Worker",
            cancellationToken);
        var credits = 10m + Enumerable.Range(1, 40).Where(i => i % 4 != 0).Sum();
        var debits = Enumerable.Range(1, 40).Where(i => i % 4 == 0).Sum();
        balance["totalCredits"]!.GetValue<decimal>().Should().Be(credits);
        balance["totalDebits"]!.GetValue<decimal>().Should().Be(debits);
        _system.WorkerStatus!.Applied.Should().Be(40);
        _system.WorkerStatus.Duplicates.Should().Be(0);
        (await rabbit.Broker.GetMessageCountAsync("consolidation.entry-recorded.dlq", cancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task CA08_com_o_broker_parado_a_gestao_segue_pronta_e_degradada_e_ao_religar_o_saldo_bate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await rabbit.Broker.StopAppAsync(cancellationToken);
        try
        {
            for (var i = 1; i <= 25; i++)
            {
                using var response = await _system.RecordAsync("Credit", i, Day, cancellationToken);
                response.StatusCode.Should().Be(HttpStatusCode.Created, "RNF-1: a gestão não depende do broker");
            }

            (await _system.Management.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
            var health = await Eventually.ValueAsync(
                token => CashFlowSystem.HealthAsync(_system.Management, token),
                health => health["status"]!.GetValue<string>() == "Degraded",
                Soon,
                "gestão degradada com o broker parado",
                cancellationToken);
            CashFlowSystem.Check(health, "rabbitmq")["status"]!.GetValue<string>().Should().Be("Degraded");
            CashFlowSystem.Check(health, "outbox-backlog")["data"]!["pendingMessages"]!.GetValue<long>().Should().Be(25);

            (await _system.Worker!.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "sem broker o Worker não está pronto");
        }
        finally
        {
            await rabbit.Broker.StartAppAsync(cancellationToken);
        }

        var balance = await Eventually.ValueAsync(
            token => _system.DailyBalanceAsync(Day, token),
            balance => balance["entriesCount"]!.GetValue<int>() == 25,
            TimeSpan.FromSeconds(30),
            "25 lançamentos consolidados após o broker voltar",
            cancellationToken);
        balance["netAmount"]!.GetValue<decimal>().Should().Be(325m);
        var recovered = await Eventually.ValueAsync(
            token => CashFlowSystem.HealthAsync(_system.Management, token),
            health => health["status"]!.GetValue<string>() == "Healthy",
            Soon,
            "gestão saudável após a volta",
            cancellationToken);
        CashFlowSystem.Check(recovered, "outbox-backlog")["data"]!["pendingMessages"]!.GetValue<long>().Should().Be(0, "a Outbox zerou");
        await Eventually.TrueAsync(
            async token => (await _system.Worker!.GetAsync(new Uri("/health/ready", UriKind.Relative), token)).StatusCode == HttpStatusCode.OK,
            Soon,
            "Worker pronto de novo",
            cancellationToken);
    }

    private static IEnumerable<decimal> Closing(JsonArray items) => items.Select(item => item!["closingBalance"]!.GetValue<decimal>());
}
