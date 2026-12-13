using CashFlow.Consolidation.Infrastructure.Messaging;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

/// <summary>Transições da pausa do consumidor (proposta §4.3) sem IO.</summary>
public sealed class ConsumerCircuitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    private static ConsumerOptions Options() => new()
    {
        PauseInitialDelay = TimeSpan.FromSeconds(1),
        PauseMaxDelay = TimeSpan.FromSeconds(30),
        HalfOpenSuccesses = 3,
        HalfOpenStableWindow = TimeSpan.FromSeconds(60),
    };

    [Fact]
    public void Comeca_conectando_e_sem_pausa()
    {
        var circuit = new ConsumerCircuit(Options());

        circuit.State.Should().Be(ConsumerState.Connecting);
        circuit.IsPaused.Should().BeFalse();
        circuit.Failures.Should().Be(0);
    }

    [Fact]
    public void Trip_so_tem_efeito_quando_esta_consumindo_e_e_idempotente()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.Trip("antes de consumir").Should().BeFalse("ainda conectando");

        circuit.MarkConsuming(Now);
        var first = circuit.Trip("banco fora");
        var second = circuit.Trip("outro handler viu o mesmo");

        first.Should().BeTrue();
        second.Should().BeFalse("só o primeiro handler dispara a pausa");
        circuit.State.Should().Be(ConsumerState.Pausing);
        circuit.PauseReason.Should().Be("banco fora");
        circuit.IsPaused.Should().BeTrue();
    }

    [Fact]
    public void Varios_handlers_disparando_ao_mesmo_tempo_produzem_um_unico_trip()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);

        var results = new bool[64];
        Parallel.For(0, results.Length, i => results[i] = circuit.Trip($"handler {i}"));

        results.Count(tripped => tripped).Should().Be(1);
    }

    [Fact]
    public void Pausa_e_probes_falhos_seguem_o_backoff_com_teto()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);
        circuit.Trip("banco fora");

        var first = circuit.MarkPaused();
        var delays = Enumerable.Range(0, 8).Select(_ => circuit.ProbeFailed()).ToList();

        circuit.State.Should().Be(ConsumerState.Paused);
        first.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(800)).And.BeLessThanOrEqualTo(TimeSpan.FromMilliseconds(1200));
        delays.Should().OnlyContain(delay => delay <= TimeSpan.FromSeconds(30));
        delays[^1].Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(24), "no teto o jitter só reduz");
        circuit.Failures.Should().Be(9);
    }

    [Fact]
    public void Retomar_entra_em_meia_abertura_e_so_zera_o_backoff_apos_sucessos_seguidos()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);
        circuit.Trip("banco fora");
        circuit.MarkPaused();
        circuit.ProbeFailed();
        circuit.MarkResuming();
        circuit.State.Should().Be(ConsumerState.Resuming);
        circuit.IsPaused.Should().BeTrue("entregas que chegarem antes do basic.consume voltam à fila");

        circuit.MarkConsuming(Now);

        circuit.State.Should().Be(ConsumerState.Consuming);
        circuit.PauseReason.Should().BeNull();
        circuit.Failures.Should().Be(2, "a retomada não apaga o histórico: uma nova queda imediata espera mais");
        circuit.RecordSuccess(Now.AddSeconds(1));
        circuit.RecordSuccess(Now.AddSeconds(2));
        circuit.Failures.Should().Be(2);
        circuit.RecordSuccess(Now.AddSeconds(3));
        circuit.Failures.Should().Be(0, "três sucessos seguidos fecham o circuito");
    }

    [Fact]
    public void Janela_de_estabilidade_tambem_fecha_o_circuito()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);
        circuit.Trip("banco fora");
        circuit.MarkPaused();
        circuit.MarkResuming();
        circuit.MarkConsuming(Now);

        circuit.RecordSuccess(Now.AddSeconds(61));

        circuit.Failures.Should().Be(0);
    }

    [Fact]
    public void Nova_queda_durante_a_meia_abertura_continua_do_backoff_anterior()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);
        circuit.Trip("banco fora");
        circuit.MarkPaused();
        circuit.ProbeFailed();
        circuit.ProbeFailed();
        circuit.MarkResuming();
        circuit.MarkConsuming(Now);
        circuit.RecordSuccess(Now.AddSeconds(1));

        circuit.Trip("caiu de novo").Should().BeTrue();
        var delay = circuit.MarkPaused();

        delay.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(6.4), "quarta falha: 8 s com jitter de 20%");
    }

    [Fact]
    public void Sucesso_fora_da_meia_abertura_nao_altera_nada()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);

        circuit.RecordSuccess(Now);

        circuit.Failures.Should().Be(0);
        circuit.State.Should().Be(ConsumerState.Consuming);
    }

    [Fact]
    public void Conectando_e_encerrado_nao_contam_como_pausa()
    {
        var circuit = new ConsumerCircuit(Options());
        circuit.MarkConsuming(Now);

        circuit.MarkConnecting();
        circuit.IsPaused.Should().BeFalse();
        circuit.MarkStopped();
        circuit.IsPaused.Should().BeFalse();
        circuit.Trip("tarde demais").Should().BeFalse();
    }
}
