using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;

namespace CashFlow.UnitTests.BuildingBlocks;

public sealed class BackoffTests
{
    [Fact]
    public void Sem_jitter_dobra_a_cada_falha_ate_o_teto()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), jitterRatio: 0);

        var delays = Enumerable.Range(0, 7).Select(_ => backoff.Next().TotalSeconds).ToList();

        delays.Should().Equal(1, 2, 4, 8, 16, 30, 30);
        backoff.Failures.Should().Be(7);
    }

    [Fact]
    public void Com_jitter_fica_dentro_da_faixa_e_nunca_passa_do_teto()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), jitterRatio: 0.2, new Random(7));

        var first = backoff.Next().TotalSeconds;
        var second = backoff.Next().TotalSeconds;
        var growing = Enumerable.Range(0, 3).Select(_ => backoff.Next().TotalSeconds).ToList();
        var capped = Enumerable.Range(0, 10).Select(_ => backoff.Next().TotalSeconds).ToList();

        first.Should().BeInRange(0.8, 1.2);
        second.Should().BeInRange(1.6, 2.4);
        growing.Should().BeInAscendingOrder().And.OnlyContain(delay => delay >= 3.2 && delay <= 19.2);
        capped.Should().OnlyContain(delay => delay >= 24 && delay <= 30, "a partir do teto o jitter só reduz; nunca passa do máximo");
    }

    [Fact]
    public void Reset_volta_ao_primeiro_intervalo()
    {
        var backoff = new Backoff(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(2), jitterRatio: 0);
        backoff.Next();
        backoff.Next();

        backoff.Reset();

        backoff.Failures.Should().Be(0);
        backoff.Next().Should().Be(TimeSpan.FromMilliseconds(200));
    }

    [Fact]
    public void Nao_estoura_com_muitas_falhas_consecutivas()
    {
        var backoff = new Backoff(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30), jitterRatio: 0);

        for (var i = 0; i < 100; i++)
        {
            backoff.Next();
        }

        backoff.Next().Should().Be(TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData(0, 30, 0.2)]
    [InlineData(1, 0.5, 0.2)]
    [InlineData(1, 30, 1.5)]
    public void Parametros_invalidos_sao_rejeitados(double initialSeconds, double maxSeconds, double jitter)
    {
        var act = () => new Backoff(TimeSpan.FromSeconds(initialSeconds), TimeSpan.FromSeconds(maxSeconds), jitter);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
