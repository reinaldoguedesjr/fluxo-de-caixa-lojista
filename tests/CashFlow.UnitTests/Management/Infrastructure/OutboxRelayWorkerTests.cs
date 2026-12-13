using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Laço de hospedagem: pausa adaptativa após falha do broker, retomada, drenagem e desligamento limpo.</summary>
public sealed class OutboxRelayWorkerTests
{
    private readonly FakeOutboxStore _store = new();
    private readonly FakeOutboxPublisher _publisher = new();
    private readonly OutboxRelayStatus _status = new();
    private readonly OutboxRelayOptions _options = new()
    {
        BatchSize = 2,
        PollingInterval = TimeSpan.FromMilliseconds(20),
        PauseInitialDelay = TimeSpan.FromMilliseconds(30),
        PauseMaxDelay = TimeSpan.FromMilliseconds(60),
    };

    [Fact]
    public async Task Falha_do_broker_pausa_e_depois_retoma_publicando_tudo()
    {
        for (var i = 0; i < 5; i++)
        {
            _store.Add();
        }

        _publisher.Then(PublishFailureKind.Unavailable);
        using var worker = CreateWorker();

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => _store.Rows.All(row => row.PublishedAt is not null), TimeSpan.FromSeconds(5));
        await worker.StopAsync(TestContext.Current.CancellationToken);

        _publisher.Published.Should().HaveCount(5);
        _status.IsPaused.Should().BeFalse("após a retomada a pausa é limpa");
        _status.TotalPublished.Should().Be(5);
        _store.Rows.Should().OnlyContain(row => row.LastError == null);
        _store.Calls.Should().Contain(call => call.StartsWith("failed(", StringComparison.Ordinal))
            .And.Contain(call => call.StartsWith("released(", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Com_conexao_bloqueada_fica_em_pausa_sem_reivindicar_linhas()
    {
        _store.Add();
        _publisher.IsBlocked = true;
        using var worker = CreateWorker();

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => _status.IsPaused, TimeSpan.FromSeconds(5));
        await Task.Delay(150, TestContext.Current.CancellationToken);

        _status.PauseReason.Should().Be("Blocked");
        _store.Calls.Should().BeEmpty("enquanto bloqueado, nenhuma tentativa");
        _store.Rows.Single().Attempts.Should().Be(0);

        _publisher.IsBlocked = false;
        await WaitUntilAsync(() => _store.Rows.Single().PublishedAt is not null, TimeSpan.FromSeconds(5));
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Sinal_de_commit_acorda_o_relay_antes_do_polling()
    {
        _options.PollingInterval = TimeSpan.FromSeconds(30);
        using var signal = new OutboxSignal();
        using var worker = CreateWorker(signal);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        _store.Add();
        signal.Notify();

        await WaitUntilAsync(() => _publisher.Published.Count == 1, TimeSpan.FromSeconds(2));
        await worker.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Desligado_por_configuracao_nao_toca_a_outbox()
    {
        _store.Add();
        _options.Enabled = false;
        using var worker = CreateWorker();

        await worker.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);

        _store.Calls.Should().BeEmpty();
    }

    private OutboxRelayWorker CreateWorker(OutboxSignal? signal = null)
    {
        var options = Options.Create(_options);
        var relay = new OutboxRelay(_store, _publisher, options, NullLogger<OutboxRelay>.Instance);
        return new OutboxRelayWorker(relay, signal ?? new OutboxSignal(), _status, options, new MessagingMetrics(), TimeProvider.System, NullLogger<OutboxRelayWorker>.Instance);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condição não satisfeita no prazo.");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
