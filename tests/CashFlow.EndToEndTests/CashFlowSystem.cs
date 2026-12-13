using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CashFlow.Consolidation.Infrastructure.Messaging;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;
using CashFlow.TestSupport.RabbitMq;
using Microsoft.Extensions.DependencyInjection;

namespace CashFlow.EndToEndTests;

/// <summary>
/// Os três processos do sistema hospedados em memória contra um broker e dois bancos reais: Management.Api com o
/// relay da Outbox, Consolidation.Worker e Consolidation.Api. O caminho é o de produção de ponta a ponta: HTTP →
/// Outbox → RabbitMQ → inbox + UPSERT → HTTP. O Worker pode ser parado e religado para os cenários de indisponibilidade.
/// </summary>
public sealed class CashFlowSystem : IAsyncDisposable
{
    private readonly RabbitMqTestServer _broker;
    private readonly IsolationScope _scope;
    private readonly ManagementApiFactory _management;
    private readonly ConsolidationApiFactory _consolidation;
    private ConsolidationWorkerFactory? _worker;
    private int _workerGeneration;

    private CashFlowSystem(RabbitMqTestServer broker, IsolationScope scope)
    {
        _broker = broker;
        _scope = scope;
        _management = new ManagementApiFactory(scope.ManagementConnectionString, broker.CreateOptions("management-api-e2e", publishTimeout: TimeSpan.FromSeconds(3)));
        _consolidation = new ConsolidationApiFactory(scope.ConsolidationConnectionString);
        Management = _management.CreateClient();
        Consolidation = _consolidation.CreateClient();
    }

    public HttpClient Management { get; }

    public HttpClient Consolidation { get; }

    public HttpClient? Worker { get; private set; }

    /// <summary>Status do consumidor do Worker em execução; nulo com o Worker parado.</summary>
    public ConsumerStatus? WorkerStatus => _worker?.Services.GetRequiredService<ConsumerStatus>();

    public static async Task<CashFlowSystem> StartAsync(PostgresTestServer postgres, RabbitMqTestServer broker, bool startWorker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(broker);

        await broker.ResetTopologyAsync(cancellationToken);
        var scope = await IsolationScope.CreateAsync(postgres, cancellationToken);
        var system = new CashFlowSystem(broker, scope);
        if (startWorker)
        {
            system.StartWorker();
        }

        return system;
    }

    /// <summary>Sobe um Worker novo, como um processo recém-iniciado: estado e contadores zerados.</summary>
    public void StartWorker()
    {
        if (_worker is not null)
        {
            throw new InvalidOperationException("O Worker já está em execução.");
        }

        _workerGeneration++;
        _worker = new ConsolidationWorkerFactory(_scope.ConsolidationConnectionString, _broker.CreateOptions($"consolidation-worker-e2e-{_workerGeneration}"));
        Worker = _worker.StartAsync();
    }

    /// <summary>Desligamento gracioso do Worker, como um SIGTERM: o host drena os handlers em voo e fecha o consumo.</summary>
    public async Task StopWorkerAsync()
    {
        if (_worker is null)
        {
            return;
        }

        var worker = _worker;
        _worker = null;
        Worker?.Dispose();
        Worker = null;
        await worker.DisposeAsync();
    }

    public async Task<HttpResponseMessage> RecordAsync(string type, decimal amount, DateOnly date, CancellationToken cancellationToken) =>
        await Management.PostAsJsonAsync("/api/entries", new { type, amount, date = Date(date) }, cancellationToken);

    public async Task RecordAcceptedAsync(string type, decimal amount, DateOnly date, CancellationToken cancellationToken)
    {
        using var response = await RecordAsync(type, amount, date, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException($"Lançamento recusado com {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }
    }

    public async Task<JsonObject> DailyBalanceAsync(DateOnly date, CancellationToken cancellationToken) =>
        (await Consolidation.GetFromJsonAsync<JsonObject>($"/api/daily-balances/{Date(date)}", cancellationToken))!;

    public async Task<JsonArray> DailyBalancesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await Consolidation.GetFromJsonAsync<JsonObject>($"/api/daily-balances?from={Date(from)}&to={Date(to)}", cancellationToken))!["items"]!.AsArray();

    public static async Task<JsonObject> HealthAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), cancellationToken);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!.AsObject();
    }

    public static JsonObject Check(JsonObject health, string name) =>
        health["checks"]!.AsArray().Single(check => check!["name"]!.GetValue<string>() == name)!.AsObject();

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async ValueTask DisposeAsync()
    {
        await StopWorkerAsync();
        Management.Dispose();
        Consolidation.Dispose();
        await _management.DisposeAsync();
        await _consolidation.DisposeAsync();
        await _scope.DisposeAsync();
    }
}
