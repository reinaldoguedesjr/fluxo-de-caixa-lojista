using CashFlow.Consolidation.Infrastructure.Messaging;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

public sealed class InFlightTrackerTests
{
    [Fact]
    public async Task Sem_handlers_em_voo_esta_drenado_na_hora()
    {
        var tracker = new InFlightTracker();

        tracker.Count.Should().Be(0);
        (await tracker.WaitUntilDrainedAsync(TimeSpan.Zero, TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Fact]
    public async Task Espera_o_ultimo_handler_terminar()
    {
        var tracker = new InFlightTracker();
        var first = tracker.Track();
        var second = tracker.Track();
        tracker.Count.Should().Be(2);

        var drained = tracker.WaitUntilDrainedAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        first.Dispose();
        drained.IsCompleted.Should().BeFalse("ainda há um handler em voo");
        second.Dispose();

        (await drained).Should().BeTrue();
        tracker.Count.Should().Be(0);
    }

    [Fact]
    public async Task Prazo_esgotado_devolve_falso_sem_lancar()
    {
        var tracker = new InFlightTracker();
        using var lease = tracker.Track();

        var drained = await tracker.WaitUntilDrainedAsync(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);

        drained.Should().BeFalse();
        tracker.Count.Should().Be(1);
    }

    [Fact]
    public void Descartar_a_mesma_lease_duas_vezes_conta_uma_so()
    {
        var tracker = new InFlightTracker();
        var lease = tracker.Track();
        tracker.Track();

        lease.Dispose();
        lease.Dispose();

        tracker.Count.Should().Be(1);
    }

    [Fact]
    public async Task Novo_handler_depois_de_drenar_reabre_a_espera()
    {
        var tracker = new InFlightTracker();
        tracker.Track().Dispose();
        (await tracker.WaitUntilDrainedAsync(TimeSpan.Zero, TestContext.Current.CancellationToken)).Should().BeTrue();

        using var lease = tracker.Track();

        (await tracker.WaitUntilDrainedAsync(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken)).Should().BeFalse();
    }
}
