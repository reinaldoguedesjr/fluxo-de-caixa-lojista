using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;

namespace CashFlow.UnitTests.BuildingBlocks;

public sealed class ChannelGateTests
{
    [Fact]
    public async Task Operacoes_concorrentes_nunca_se_sobrepoem()
    {
        using var gate = new ChannelGate();
        var inFlight = 0;
        var maxObserved = 0;

        var tasks = Enumerable.Range(0, 32).Select(_ => gate.RunAsync(async token =>
        {
            var now = Interlocked.Increment(ref inFlight);
            InterlockedMax(ref maxObserved, now);
            await Task.Delay(2, token);
            Interlocked.Decrement(ref inFlight);
        }, TestContext.Current.CancellationToken));

        await Task.WhenAll(tasks);

        maxObserved.Should().Be(1, "o canal exige exclusão mútua entre publicações e acks");
        gate.IsHeld.Should().BeFalse();
    }

    [Fact]
    public async Task Excecao_dentro_da_operacao_libera_o_canal()
    {
        using var gate = new ChannelGate();

        var act = () => gate.RunAsync(_ => throw new InvalidOperationException("falhou"), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>();
        gate.IsHeld.Should().BeFalse();
        (await gate.RunAsync(_ => Task.FromResult(42), TestContext.Current.CancellationToken)).Should().Be(42);
    }

    [Fact]
    public async Task Cancelamento_na_espera_nao_entra_na_operacao()
    {
        using var gate = new ChannelGate();
        using var holder = new SemaphoreSlim(0);
        var holding = gate.RunAsync(token => holder.WaitAsync(token), CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var act = () => gate.RunAsync(_ => Task.FromResult(true), cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        holder.Release();
        await holding;
        gate.IsHeld.Should().BeFalse();
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        do
        {
            current = target;
            if (value <= current)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref target, value, current) != current);
    }
}
