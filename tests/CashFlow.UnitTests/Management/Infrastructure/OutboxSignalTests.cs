using CashFlow.Management.Infrastructure.Outbox;

namespace CashFlow.UnitTests.Management.Infrastructure;

public sealed class OutboxSignalTests
{
    [Fact]
    public async Task Sinal_acorda_quem_espera()
    {
        using var signal = new OutboxSignal();
        var waiting = signal.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        signal.Notify();

        (await waiting).Should().BeTrue();
    }

    [Fact]
    public async Task Sem_sinal_a_espera_termina_pelo_intervalo()
    {
        using var signal = new OutboxSignal();

        (await signal.WaitAsync(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public async Task Varios_sinais_seguidos_valem_por_um()
    {
        using var signal = new OutboxSignal();
        for (var i = 0; i < 10; i++)
        {
            signal.Notify();
        }

        (await signal.WaitAsync(TimeSpan.Zero, TestContext.Current.CancellationToken)).Should().BeTrue();
        (await signal.WaitAsync(TimeSpan.Zero, TestContext.Current.CancellationToken)).Should().BeFalse("o sinal é coalescido: dez commits geram uma passada");
    }

    [Fact]
    public void Sinais_concorrentes_nao_lancam()
    {
        using var signal = new OutboxSignal();

        var act = () => Parallel.For(0, 1000, _ => signal.Notify());

        act.Should().NotThrow();
    }
}
