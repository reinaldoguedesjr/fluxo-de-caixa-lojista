using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CashFlow.Management.Application.Entries;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;

namespace CashFlow.IntegrationTests.Management;

/// <summary>CA-01 e CA-02 do SDD: a API real, em processo, contra PostgreSQL real.</summary>
public sealed class EntryEndpointsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IsolationScope _scope = null!;
    private ManagementApiFactory _factory = null!;
    private HttpClient _client = null!;

    // Ontem em UTC é "hoje ou passado" em qualquer fuso; depois de amanhã é futuro em qualquer fuso.
    private static string SafeDate => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private static string FutureDate => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        _scope = await IsolationScope.CreateAsync(postgres.Server, TestContext.Current.CancellationToken);
        _factory = new ManagementApiFactory(_scope.ManagementConnectionString);
        _client = _factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _scope.DisposeAsync();
    }

    [Fact]
    public async Task Post_valido_responde_201_com_location_e_o_get_devolve_o_mesmo_lancamento()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = new { type = "Credit", amount = 1000.50m, date = SafeDate, description = "venda balcão" };

        var response = await _client.PostAsJsonAsync("/api/entries", body, cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<EntryResponse>(Json, cancellationToken);
        created.Should().NotBeNull();
        created!.Type.Should().Be("Credit");
        created.Amount.Should().Be(1000.50m);
        created.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).Should().Be(SafeDate);
        created.Description.Should().Be("venda balcão");
        created.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        response.Headers.Location.Should().Be(new Uri($"/api/entries/{created.Id}", UriKind.Relative));

        var fetched = await _client.GetFromJsonAsync<EntryResponse>(response.Headers.Location, Json, cancellationToken);
        fetched.Should().Be(created);
    }

    [Theory]
    [InlineData("""{"type":"Credit","amount":0,"date":"%DATE%"}""", "amount")]
    [InlineData("""{"type":"Credit","amount":-10,"date":"%DATE%"}""", "amount")]
    [InlineData("""{"type":"Credit","amount":10.001,"date":"%DATE%"}""", "amount")]
    [InlineData("""{"type":"Credit","amount":10000000000000000.00,"date":"%DATE%"}""", "amount")]
    [InlineData("""{"type":"Transfer","amount":10,"date":"%DATE%"}""", "type")]
    [InlineData("""{"amount":10,"date":"%DATE%"}""", "type")]
    [InlineData("""{"type":"Credit","amount":10,"date":"%FUTURE%"}""", "date")]
    [InlineData("""{"type":"Credit","amount":10}""", "date")]
    [InlineData("""{"type":"Credit","amount":"abc","date":"%DATE%"}""", "amount")]
    public async Task Post_invalido_responde_400_apontando_o_campo(string template, string expectedField)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var json = template.Replace("%DATE%", SafeDate, StringComparison.Ordinal).Replace("%FUTURE%", FutureDate, StringComparison.Ordinal);

        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await _client.PostAsync(new Uri("/api/entries", UriKind.Relative), content, cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        problem!["status"]!.GetValue<int>().Should().Be(400);
        problem["title"]!.GetValue<string>().Should().Be("Requisição inválida");
        problem["errors"]!.AsObject().Should().ContainKey(expectedField);
    }

    [Fact]
    public async Task Json_malformado_responde_400_problem_details_sem_stack_trace()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var content = new StringContent("{ isto não é json", Encoding.UTF8, "application/json");

        var response = await _client.PostAsync(new Uri("/api/entries", UriKind.Relative), content, cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var raw = await response.Content.ReadAsStringAsync(cancellationToken);
        raw.Should().Contain("\"status\":400").And.NotContainEquivalentOf("exception").And.NotContain("   at ");
    }

    [Fact]
    public async Task Get_de_id_desconhecido_responde_404_problem_details()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var response = await _client.GetAsync(new Uri($"/api/entries/{Guid.CreateVersion7()}", UriKind.Relative), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        problem!["title"]!.GetValue<string>().Should().Be("Recurso não encontrado");
    }

    [Fact]
    public async Task Listagem_filtra_pagina_e_rejeita_parametros_invalidos()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        foreach (var (type, amount) in new[] { ("Credit", 1m), ("Debit", 2m), ("Credit", 3m) })
        {
            (await _client.PostAsJsonAsync("/api/entries", new { type, amount, date = SafeDate }, cancellationToken)).EnsureSuccessStatusCode();
        }

        var credits = await _client.GetFromJsonAsync<PagedResponse<EntryResponse>>($"/api/entries?type=credit&from={SafeDate}&to={SafeDate}&pageSize=1", Json, cancellationToken);
        credits!.TotalCount.Should().Be(2);
        credits.Items.Should().ContainSingle().Which.Amount.Should().Be(1m);
        credits.Page.Should().Be(1);
        credits.PageSize.Should().Be(1);

        var tooLarge = await _client.GetAsync(new Uri("/api/entries?pageSize=500", UriKind.Relative), cancellationToken);
        tooLarge.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooLarge.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!["errors"]!.AsObject().Should().ContainKey("pageSize");

        var notANumber = await _client.GetAsync(new Uri("/api/entries?page=abc", UriKind.Relative), cancellationToken);
        notANumber.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Correlation_id_e_devolvido_gerado_quando_ausente_e_substituido_quando_invalido()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using var withHeader = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        withHeader.Headers.Add("X-Correlation-Id", "pedido-42");
        var echoed = await _client.SendAsync(withHeader, cancellationToken);
        echoed.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be("pedido-42");

        var generated = await _client.GetAsync(new Uri("/health/live", UriKind.Relative), cancellationToken);
        Guid.TryParse(generated.Headers.GetValues("X-Correlation-Id").Single(), out _).Should().BeTrue();

        using var withBadHeader = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        withBadHeader.Headers.Add("X-Correlation-Id", "quebra de linha\\n{\"json\":1}");
        var replaced = await _client.SendAsync(withBadHeader, cancellationToken);
        replaced.Headers.GetValues("X-Correlation-Id").Single().Should().NotContain("json");
    }

    [Fact]
    public async Task Health_live_ready_e_agregado_respondem_com_detalhe_do_backlog()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        (await _client.PostAsJsonAsync("/api/entries", new { type = "Credit", amount = 1m, date = SafeDate }, cancellationToken)).EnsureSuccessStatusCode();

        (await _client.GetAsync(new Uri("/health/live", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync(new Uri("/health/ready", UriKind.Relative), cancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Sem broker configurado neste teste, o agregado é Degraded por causa do check "rabbitmq", e só por ele:
        // broker fora degrada a publicação, não a gestão (RNF-1). O ready acima continua 200.
        var aggregate = await _client.GetFromJsonAsync<JsonObject>("/health", cancellationToken);
        aggregate!["status"]!.GetValue<string>().Should().Be("Degraded");
        var checks = aggregate["checks"]!.AsArray();
        checks.Single(check => check!["name"]!.GetValue<string>() == "rabbitmq")!["status"]!.GetValue<string>().Should().Be("Degraded");
        checks.Where(check => check!["name"]!.GetValue<string>() != "rabbitmq").Should().OnlyContain(check => check!["status"]!.GetValue<string>() == "Healthy");
        var backlog = checks.Single(check => check!["name"]!.GetValue<string>() == "outbox-backlog")!;
        backlog["data"]!["pendingMessages"]!.GetValue<long>().Should().Be(1, "o relay está desligado neste teste, então a mensagem fica pendente");
    }

    [Fact]
    public async Task Documento_openapi_e_servido()
    {
        var response = await _client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("/api/entries");
    }
}
