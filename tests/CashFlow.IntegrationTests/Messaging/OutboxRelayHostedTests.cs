using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.TestSupport;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>A API real com o relay hospedado, contra broker real: T8 (broker fora durante a publicação) e a latência do sinal de commit.</summary>
[Collection("rabbitmq")]
public sealed class OutboxRelayHostedTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private IsolationScope _scope = null!;
    private ManagementApiFactory _factory = null!;
    private HttpClient _client = null!;

    private static string SafeDate => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await rabbit.Broker.ResetTopologyAsync(cancellationToken);
        _scope = await IsolationScope.CreateAsync(postgres.Server, cancellationToken);
        _factory = new ManagementApiFactory(_scope.ManagementConnectionString, rabbit.Broker.CreateOptions("management-api-test", publishTimeout: TimeSpan.FromSeconds(3)));
        _client = _factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _scope.DisposeAsync();
    }

    [Fact]
    public async Task Lancamento_aceito_e_publicado_em_seguida_pelo_sinal_de_commit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("/api/entries", new { type = "Credit", amount = 99.90m, date = SafeDate }, cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var received = await Eventually.ValueAsync(
            token => rabbit.Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 10, token),
            messages => messages.Count == 1,
            TimeSpan.FromSeconds(10),
            "evento publicado",
            cancellationToken);
        received.Single().Properties.Type.Should().Be("entry.recorded.v1");
        JsonNode.Parse(received.Single().Body)!["amount"]!.GetValue<decimal>().Should().Be(99.90m);
        (await OutboxSeed.CountAsync(_scope, cancellationToken)).Should().Be(new OutboxCounts(Published: 1, Pending: 0, WithError: 0, MaxAttempts: 1));

        var health = await _client.GetFromJsonAsync<JsonObject>("/health", cancellationToken);
        health!["status"]!.GetValue<string>().Should().Be("Healthy");
    }

    [Fact]
    public async Task T8_broker_parado_nao_impede_lancamentos_e_tudo_e_publicado_quando_ele_volta()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await rabbit.Broker.StopAppAsync(cancellationToken);
        try
        {
            var responses = new List<HttpStatusCode>();
            for (var i = 0; i < 50; i++)
            {
                var response = await _client.PostAsJsonAsync("/api/entries", new { type = i % 2 == 0 ? "Credit" : "Debit", amount = 1.00m + i, date = SafeDate }, cancellationToken);
                responses.Add(response.StatusCode);
            }

            responses.Should().AllBeEquivalentTo(HttpStatusCode.Created, "RNF-1: a gestão não depende do broker");

            (await _client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK, "a prontidão só depende do PostgreSQL da gestão");
            var health = await _client.GetFromJsonAsync<JsonObject>("/health", cancellationToken);
            health!["status"]!.GetValue<string>().Should().Be("Degraded");
            var checks = health["checks"]!.AsArray();
            checks.Single(check => check!["name"]!.GetValue<string>() == "rabbitmq")!["status"]!.GetValue<string>().Should().Be("Degraded");
            checks.Single(check => check!["name"]!.GetValue<string>() == "outbox-backlog")!["data"]!["pendingMessages"]!.GetValue<long>().Should().Be(50);

            var pending = await OutboxSeed.CountAsync(_scope, cancellationToken);
            pending.Published.Should().Be(0);
            pending.Pending.Should().Be(50);
        }
        finally
        {
            await rabbit.Broker.StartAppAsync(cancellationToken);
        }

        var counts = await Eventually.ValueAsync(
            token => OutboxSeed.CountAsync(_scope, token),
            result => result.Published == 50,
            TimeSpan.FromSeconds(30),
            "50 mensagens publicadas após o broker voltar",
            cancellationToken);
        counts.Pending.Should().Be(0);
        (await rabbit.Broker.GetMessageCountAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken)).Should().Be(50);

        var recovered = await Eventually.ValueAsync(
            token => _client.GetFromJsonAsync<JsonObject>("/health", token),
            health => health!["status"]!.GetValue<string>() == "Healthy",
            TimeSpan.FromSeconds(10),
            "health agregado saudável após a volta",
            cancellationToken);
        recovered!["checks"]!.AsArray().Single(check => check!["name"]!.GetValue<string>() == "rabbitmq")!["data"]!["relayTotalPublished"]!.GetValue<long>().Should().Be(50);
    }
}
