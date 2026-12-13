using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.TestSupport;
using CashFlow.TestSupport.Hosting;
using CashFlow.TestSupport.Postgres;
using CashFlow.TestSupport.RabbitMq;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>
/// O trace da requisição que registra o lançamento segue pela Outbox, pelo cabeçalho AMQP e pelo consumo (ADR-0013):
/// um único trace-id do POST ao UPSERT. Hosts reais em processo, broker e bancos reais.
/// </summary>
[Collection("rabbitmq")]
public sealed class TracePropagationTests(PostgresContainerFixture postgres, RabbitMqContainerFixture rabbit) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 12);

    private IsolationScope _scope = null!;

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await rabbit.Broker.ResetTopologyAsync(cancellationToken);
        _scope = await IsolationScope.CreateAsync(postgres.Server, cancellationToken);
    }

    public async ValueTask DisposeAsync() => await _scope.DisposeAsync();

    [Fact]
    public async Task Traceparent_da_requisicao_vai_para_a_outbox_e_para_o_cabecalho_da_mensagem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var api = new ManagementApiFactory(_scope.ManagementConnectionString, rabbit.Broker.CreateOptions("management-api-trace", publishTimeout: TimeSpan.FromSeconds(3)));
        using var client = api.CreateClient();
        // O escopo é a instância do host: outros hosts e testes no mesmo processo publicam medidores com o mesmo nome.
        using var recorded = new MetricCollector<long>(api.Services.GetRequiredService<ManagementMetrics>(), ManagementMetrics.MeterName, "cashflow.management.entries_recorded");
        var traceId = ActivityTraceId.CreateRandom();
        var requestSpanId = ActivitySpanId.CreateRandom();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/entries")
        {
            Content = JsonContent.Create(new { type = "Credit", amount = 12.34m, date = TestEvents.Date(Day) }),
        };
        request.Headers.Add("traceparent", $"00-{traceId}-{requestSpanId}-01");
        var response = await client.SendAsync(request, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var received = await Eventually.ValueAsync(
            token => rabbit.Broker.DrainAsync(CashFlowTopology.EntryRecordedQueue, 10, token),
            messages => messages.Count == 1,
            TimeSpan.FromSeconds(10),
            "evento publicado",
            cancellationToken);

        var header = AmqpHeaders.GetTraceParent(received.Single().Properties);
        header.Should().NotBeNull("a mensagem carrega o traceparent");
        ActivityContext.TryParse(header, null, out var context).Should().BeTrue();
        context.TraceId.Should().Be(traceId, "o consumo vai cair no mesmo trace do POST");
        context.SpanId.Should().NotBe(requestSpanId, "o pai da mensagem é o span de publicação, filho do span da requisição");

        await using var connection = await _scope.ManagementDataSource.OpenConnectionAsync(cancellationToken);
        var stored = await connection.QuerySingleAsync<string?>("SELECT trace_parent FROM management.outbox_messages");
        stored.Should().StartWith($"00-{traceId}-", "a Outbox guarda o contexto da requisição para o relay, que roda fora dela");

        recorded.GetMeasurementSnapshot().Where(m => Equals(m.Tags["type"], "Credit")).Sum(m => m.Value).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task Consumo_abre_span_filho_do_traceparent_da_mensagem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var consumed = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingActivitySource.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.Kind == ActivityKind.Consumer)
                {
                    lock (consumed)
                    {
                        consumed.Add(activity);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        await using var worker = new ConsolidationWorkerFactory(_scope.ConsolidationConnectionString, rabbit.Broker.CreateOptions("consolidation-worker-trace"));
        using var client = worker.StartAsync();
        await Eventually.TrueAsync(async token => (await client.GetAsync(new Uri("/health/ready", UriKind.Relative), token)).IsSuccessStatusCode, TimeSpan.FromSeconds(20), "Worker consumindo", cancellationToken);

        var traceId = ActivityTraceId.CreateRandom();
        var publishSpanId = ActivitySpanId.CreateRandom();
        var integrationEvent = TestEvents.Credit(Day, 50m);
        var properties = TestEvents.Properties(integrationEvent.EventId);
        AmqpHeaders.SetTraceParent(properties, $"00-{traceId}-{publishSpanId}-01");
        await rabbit.Broker.PublishRawAsync(properties, TestEvents.Body(integrationEvent), cancellationToken);

        var activity = await Eventually.ValueAsync(
            _ =>
            {
                lock (consumed)
                {
                    return Task.FromResult(consumed.FirstOrDefault(a => a.TraceId == traceId));
                }
            },
            found => found is not null,
            TimeSpan.FromSeconds(20),
            "span de consumo no trace da mensagem",
            cancellationToken);

        activity!.ParentSpanId.Should().Be(publishSpanId);
        activity.DisplayName.Should().Be($"{CashFlowTopology.EntryRecordedQueue} process");
        activity.Status.Should().NotBe(ActivityStatusCode.Error);
        activity.GetTagItem("messaging.rabbitmq.delivery_outcome").Should().Be("Ack");
        activity.GetTagItem("messaging.message.id").Should().Be(integrationEvent.EventId.ToString());
    }
}
