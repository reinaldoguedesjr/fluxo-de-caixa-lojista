using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CashFlow.Consolidation.Application.Balances;
using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Entries;
using CashFlow.Consolidation.Infrastructure.Persistence;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;

namespace CashFlow.IntegrationTests.Consolidation;

/// <summary>CA-04, CA-05 e CA-06 na borda HTTP: a Consolidation.Api real, em processo, contra PostgreSQL real.</summary>
public sealed class DailyBalanceEndpointsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Day = new(2026, 12, 12);

    private IsolationScope _scope = null!;
    private ConsolidationApiFactory _factory = null!;
    private HttpClient _client = null!;
    private DailyBalanceRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _scope = await IsolationScope.CreateAsync(postgres.Server, TestContext.Current.CancellationToken);
        _factory = new ConsolidationApiFactory(_scope.ConsolidationConnectionString);
        _client = _factory.CreateClient();
        _repository = new DailyBalanceRepository(_scope.ConsolidationDataSource, TimeProvider.System);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _scope.DisposeAsync();
    }

    [Fact]
    public async Task Dia_sem_lancamentos_responde_200_com_zeros_e_consolidated_at_nulo()
    {
        var balance = await _client.GetFromJsonAsync<DailyBalanceResponse>($"/api/daily-balances/{Day:yyyy-MM-dd}", Json, TestContext.Current.CancellationToken);

        balance.Should().BeEquivalentTo(new { Date = Day, TotalCredits = 0m, TotalDebits = 0m, NetAmount = 0m, ClosingBalance = 0m, EntriesCount = 0, ConsolidatedAt = (DateTimeOffset?)null });
    }

    [Fact]
    public async Task Dia_com_mais_debitos_tem_liquido_negativo_e_acumulado_vem_dos_dias_anteriores()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ApplyAsync(Day.AddDays(-10), EntryType.Credit, 1000m);
        await ApplyAsync(Day, EntryType.Credit, 100m);
        await ApplyAsync(Day, EntryType.Debit, 250.50m);

        var balance = await _client.GetFromJsonAsync<DailyBalanceResponse>($"/api/daily-balances/{Day:yyyy-MM-dd}", Json, cancellationToken);

        balance!.NetAmount.Should().Be(-150.50m, "CA-04");
        balance.ClosingBalance.Should().Be(849.50m);
        balance.EntriesCount.Should().Be(2);
        balance.ConsolidatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Periodo_inclui_dias_vazios_e_lancamento_retroativo_muda_o_acumulado_dos_dias_seguintes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ApplyAsync(Day, EntryType.Credit, 100m);
        await ApplyAsync(Day.AddDays(2), EntryType.Debit, 30m);
        var url = $"/api/daily-balances?from={Day:yyyy-MM-dd}&to={Day.AddDays(2):yyyy-MM-dd}";

        var before = await _client.GetFromJsonAsync<DailyBalancesResponse>(url, Json, cancellationToken);
        before!.Items.Select(item => item.ClosingBalance).Should().ContainInOrder(100m, 100m, 70m);
        before.Items[1].EntriesCount.Should().Be(0, "o dia do meio não tem lançamentos e mesmo assim aparece");

        await ApplyAsync(Day.AddDays(-3), EntryType.Credit, 1000m);
        var after = await _client.GetFromJsonAsync<DailyBalancesResponse>(url, Json, cancellationToken);

        after!.Items.Select(item => item.ClosingBalance).Should().ContainInOrder(1100m, 1100m, 1070m); // CA-05
        after.Items.Select(item => item.NetAmount).Should().ContainInOrder(100m, 0m, -30m); // os totais de cada dia não mudam
    }

    [Theory]
    [InlineData("?from=2026-01-01&to=2027-01-02", "to")]
    [InlineData("?from=2026-01-02&to=2026-01-01", "from")]
    [InlineData("?to=2026-01-01", "from")]
    [InlineData("?from=2026-01-01", "to")]
    public async Task Periodo_invalido_responde_400_apontando_o_campo(string query, string expectedField)
    {
        var response = await _client.GetAsync(new Uri($"/api/daily-balances{query}", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken);
        problem!["title"]!.GetValue<string>().Should().Be("Requisição inválida");
        problem["errors"]!.AsObject().Should().ContainKey(expectedField);
    }

    [Fact]
    public async Task Periodo_de_366_dias_e_aceito()
    {
        var response = await _client.GetAsync(new Uri("/api/daily-balances?from=2026-01-01&to=2027-01-01", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<DailyBalancesResponse>(Json, TestContext.Current.CancellationToken))!.Items.Should().HaveCount(366);
    }

    [Theory]
    [InlineData("/api/daily-balances/ontem")]
    [InlineData("/api/daily-balances/2026-13-45")]
    [InlineData("/api/daily-balances?from=abc&to=2026-01-01")]
    public async Task Data_mal_formada_responde_400_problem_details(string url)
    {
        var response = await _client.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadFromJsonAsync<JsonObject>(TestContext.Current.CancellationToken))!["title"]!.GetValue<string>().Should().Be("Requisição inválida");
    }

    [Fact]
    public async Task Health_depende_so_do_postgres_da_consolidacao_e_devolve_correlation_id()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var ready = await _client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("X-Correlation-Id", "saldo-1");
        var health = await _client.SendAsync(request, cancellationToken);
        health.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be("saldo-1");
        var report = await health.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        report!["status"]!.GetValue<string>().Should().Be("Healthy");
        report["checks"]!.AsArray().Select(check => check!["name"]!.GetValue<string>()).Should().BeEquivalentTo("postgres");
    }

    private Task<ConsolidationOutcome> ApplyAsync(DateOnly date, EntryType type, decimal amount) =>
        _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), type, amount, date), TestContext.Current.CancellationToken);
}
