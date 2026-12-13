using CashFlow.Management.Infrastructure.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Regras do relay (proposta §8.3) com Outbox em memória e publisher roteirizado.</summary>
public sealed class OutboxRelayTests
{
    private readonly FakeOutboxStore _store = new();
    private readonly FakeOutboxPublisher _publisher = new();
    private readonly OutboxRelayOptions _options = new() { BatchSize = 3, LeaseDuration = TimeSpan.FromSeconds(30) };

    private OutboxRelay Relay => new(_store, _publisher, Options.Create(_options), NullLogger<OutboxRelay>.Instance);

    [Fact]
    public async Task Sem_pendentes_a_passada_e_ociosa()
    {
        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(OutboxRelayCycle.Idle);
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Com_um_canal_publica_em_ordem_e_marca_o_lote_em_um_comando()
    {
        var first = _store.Add();
        var second = _store.Add();

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 2, Published: 2, Unroutable: 0, PauseReason: null, Drain: false));
        _publisher.Published.Should().Equal(first.MessageId, second.MessageId);
        _store.Rows.Should().OnlyContain(row => row.PublishedAt != null && row.Attempts == 1 && row.LockedUntil == null);
        _store.Calls.Should().Equal("claim(3)", "published(1,2)");
    }

    [Fact]
    public async Task Com_varios_canais_publica_em_paralelo_ate_o_limite_do_transporte()
    {
        _options.BatchSize = 6;
        _publisher.MaxConcurrentPublishes = 3;
        _publisher.Latency = TimeSpan.FromMilliseconds(80);
        for (var i = 0; i < 6; i++)
        {
            _store.Add();
        }

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 6, Published: 6, Unroutable: 0, PauseReason: null, Drain: true));
        _publisher.MaxObservedInFlight.Should().Be(3, "o grau de paralelismo é o número de canais do publisher");
        _publisher.Published.Should().BeEquivalentTo(_store.Rows.Select(row => row.MessageId), "a ordem dentro do lote não é garantida");
        _store.Rows.Should().OnlyContain(row => row.PublishedAt != null && row.LockedUntil == null);
        _store.Calls.Should().Equal("claim(6)", "published(1,2,3,4,5,6)");
    }

    [Fact]
    public async Task Em_paralelo_a_falha_do_broker_nao_inicia_as_mensagens_seguintes()
    {
        _options.BatchSize = 4;
        _publisher.MaxConcurrentPublishes = 2;
        _publisher.Latency = TimeSpan.FromMilliseconds(150);
        var done = _store.Add();
        var failed = _store.Add();
        var untouched1 = _store.Add();
        var untouched2 = _store.Add();
        _publisher.FailFor(failed.MessageId, PublishFailureKind.Unavailable);

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 4, Published: 1, Unroutable: 0, PauseReason: PublishFailureKind.Unavailable, Drain: false));
        done.PublishedAt.Should().NotBeNull("a mensagem que já estava em voo termina e é marcada");
        failed.LastError.Should().StartWith("Unavailable:");
        untouched1.Attempts.Should().Be(0);
        untouched2.Attempts.Should().Be(0);
        _store.Calls.Should().Equal("claim(4)", "published(1)", "failed(2)", "released(3,4)");
    }

    [Fact]
    public async Task Lote_cheio_sem_falha_pede_drenagem()
    {
        for (var i = 0; i < 3; i++)
        {
            _store.Add();
        }

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Drain.Should().BeTrue();
        cycle.Published.Should().Be(3);
    }

    [Fact]
    public async Task Mensagem_nao_roteavel_e_reagendada_sozinha_e_as_demais_seguem()
    {
        var returned = _store.Add(messageType: "entry.unknown.v9");
        var next = _store.Add();
        _publisher.Then(PublishFailureKind.Unroutable);

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 2, Published: 1, Unroutable: 1, PauseReason: null, Drain: false));
        _publisher.Published.Should().Equal(next.MessageId);
        returned.PublishedAt.Should().BeNull();
        returned.Attempts.Should().Be(1);
        returned.LastError.Should().StartWith("Unroutable:").And.Contain("falha simulada");
        returned.LockedUntil.Should().Be(_store.Now + TimeSpan.FromSeconds(2), "primeira tentativa: 2 s");
    }

    [Theory]
    [InlineData(PublishFailureKind.Rejected)]
    [InlineData(PublishFailureKind.Blocked)]
    [InlineData(PublishFailureKind.Unavailable)]
    public async Task Falha_do_broker_interrompe_o_lote_devolve_o_resto_e_pede_pausa(PublishFailureKind kind)
    {
        var done = _store.Add();
        var failed = _store.Add();
        var untouched = _store.Add();
        _publisher.Then(null).Then(kind);

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.Should().Be(new OutboxRelayCycle(Claimed: 3, Published: 1, Unroutable: 0, PauseReason: kind, Drain: false));
        cycle.Paused.Should().BeTrue();
        done.PublishedAt.Should().NotBeNull();
        failed.PublishedAt.Should().BeNull();
        failed.Attempts.Should().Be(1);
        failed.LastError.Should().StartWith($"{kind}:");
        failed.LockedUntil.Should().Be(_store.Now, "falha de broker não espera por mensagem: a pausa é do relay");
        untouched.Attempts.Should().Be(0, "linha não tentada devolve a tentativa contada no claim");
        untouched.LockedUntil.Should().BeNull();
        untouched.LastError.Should().BeNull();
        _store.Calls.Should().Equal("claim(3)", "published(1)", "failed(2)", "released(3)");
    }

    [Fact]
    public async Task Com_conexao_bloqueada_nao_reivindica_nada()
    {
        _store.Add();
        _publisher.IsBlocked = true;

        var cycle = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        cycle.PauseReason.Should().Be(PublishFailureKind.Blocked);
        cycle.Claimed.Should().Be(0);
        _store.Calls.Should().BeEmpty();
        _store.Rows.Single().Attempts.Should().Be(0);
    }

    [Fact]
    public async Task Linha_com_lease_vigente_nao_e_reivindicada_de_novo()
    {
        _store.Add();
        _publisher.Then(PublishFailureKind.Unroutable);
        await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        var second = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);

        second.Should().Be(OutboxRelayCycle.Idle);
        _store.Now += TimeSpan.FromSeconds(3);
        var third = await Relay.RunCycleAsync(TestContext.Current.CancellationToken);
        third.Published.Should().Be(1);
        _store.Rows.Single().Attempts.Should().Be(2);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(5, 32)]
    [InlineData(9, 300)]
    [InlineData(50, 300)]
    public void Backoff_por_mensagem_dobra_ate_o_teto(int attempts, int expectedSeconds)
    {
        OutboxRelay.UnroutableRetryDelay(attempts, TimeSpan.FromMinutes(5)).Should().Be(TimeSpan.FromSeconds(expectedSeconds));
    }
}
