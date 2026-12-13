using CashFlow.Consolidation.Infrastructure.Messaging;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

public sealed class ConsumerOptionsTests
{
    [Fact]
    public void Padroes_sao_os_da_proposta_e_sao_validos()
    {
        var options = new ConsumerOptions();

        options.Prefetch.Should().Be(16);
        options.DispatchConcurrency.Should().Be(4);
        options.RetryDelays.Should().Equal(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        options.PauseInitialDelay.Should().Be(TimeSpan.FromSeconds(1));
        options.PauseMaxDelay.Should().Be(TimeSpan.FromSeconds(30));
        options.HalfOpenSuccesses.Should().Be(5);
        options.HalfOpenStableWindow.Should().Be(TimeSpan.FromSeconds(60));
        options.ShutdownDrainTimeout.Should().Be(TimeSpan.FromSeconds(10));
        options.IsValid().Should().BeTrue();
    }

    [Fact]
    public void Prefetch_menor_que_o_dispatch_e_invalido()
    {
        var options = new ConsumerOptions { Prefetch = 2, DispatchConcurrency = 4 };

        options.IsValid().Should().BeFalse("handlers ociosos esperando o broker entregar");
    }

    [Fact]
    public void Lista_vazia_de_retries_e_valida_e_desliga_as_tentativas_em_processo()
    {
        var options = new ConsumerOptions { RetryDelays = [] };

        options.IsValid().Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Invalidas))]
    public void Valores_fora_da_faixa_sao_invalidos(ConsumerOptions options, string reason) =>
        options.IsValid().Should().BeFalse(reason);

    public static TheoryData<ConsumerOptions, string> Invalidas() => new()
    {
        { new ConsumerOptions { Prefetch = 0, DispatchConcurrency = 0 }, "prefetch zero significa sem limite" },
        { new ConsumerOptions { RetryDelays = [TimeSpan.FromSeconds(-1)] }, "espera negativa" },
        { new ConsumerOptions { ProbeTimeout = TimeSpan.Zero }, "probe sem prazo" },
        { new ConsumerOptions { PauseInitialDelay = TimeSpan.Zero }, "pausa inicial zero" },
        { new ConsumerOptions { PauseMaxDelay = TimeSpan.FromMilliseconds(500) }, "teto menor que a pausa inicial" },
        { new ConsumerOptions { HalfOpenSuccesses = 0 }, "meia-abertura sem critério" },
        { new ConsumerOptions { HalfOpenStableWindow = TimeSpan.Zero }, "janela de estabilidade zero" },
        { new ConsumerOptions { ShutdownDrainTimeout = TimeSpan.Zero }, "desligamento sem drenagem" },
    };
}
