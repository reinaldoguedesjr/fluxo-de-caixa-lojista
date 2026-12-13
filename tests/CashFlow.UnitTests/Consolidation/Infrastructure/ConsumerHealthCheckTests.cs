using CashFlow.Consolidation.Infrastructure.Health;
using CashFlow.Consolidation.Infrastructure.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

/// <summary>Prontidão do Worker: só consumindo é saudável; sem broker ou em pausa sai do rodízio sem ser reiniciado.</summary>
public sealed class ConsumerHealthCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ConsumerState.Consuming, HealthStatus.Healthy)]
    [InlineData(ConsumerState.Connecting, HealthStatus.Unhealthy)]
    [InlineData(ConsumerState.Pausing, HealthStatus.Unhealthy)]
    [InlineData(ConsumerState.Paused, HealthStatus.Unhealthy)]
    [InlineData(ConsumerState.Resuming, HealthStatus.Unhealthy)]
    [InlineData(ConsumerState.Stopped, HealthStatus.Unhealthy)]
    public async Task Estado_do_consumidor_define_o_status(ConsumerState state, HealthStatus expected)
    {
        var status = new ConsumerStatus();
        status.SetState(state, "banco fora", Now);

        var result = await new ConsumerHealthCheck(status).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.Should().Be(expected);
        result.Data["state"].Should().Be(state.ToString());
    }

    [Fact]
    public async Task Em_pausa_expoe_motivo_inicio_e_contadores()
    {
        var status = new ConsumerStatus();
        status.RecordApplied();
        status.RecordApplied();
        status.RecordDuplicate();
        status.RecordPoison();
        status.RecordRequeued();
        status.RecordRetry();
        status.RecordChannelFailure();
        status.RecordError("timeout no banco");
        status.SetState(ConsumerState.Pausing, "InfrastructureDown: NpgsqlException", Now);

        var result = await new ConsumerHealthCheck(status).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Data.Should().Contain("pauseReason", "InfrastructureDown: NpgsqlException");
        result.Data.Should().Contain("pausedSince", Now);
        result.Data.Should().Contain("lastError", "timeout no banco");
        result.Data.Should().Contain("applied", 2L).And.Contain("duplicates", 1L).And.Contain("poison", 1L)
            .And.Contain("requeued", 1L).And.Contain("retries", 1L).And.Contain("pauses", 1L).And.Contain("channelFailures", 1L);
    }

    [Fact]
    public void Retomar_limpa_o_motivo_mas_mantem_a_contagem_de_pausas()
    {
        var status = new ConsumerStatus();
        status.SetState(ConsumerState.Consuming, null, Now);
        status.SetState(ConsumerState.Pausing, "banco fora", Now);
        status.SetState(ConsumerState.Paused, null, Now);
        status.SetState(ConsumerState.Resuming, null, Now);
        status.PauseReason.Should().Be("banco fora", "a pausa ainda está em curso");

        status.SetState(ConsumerState.Consuming, null, Now.AddSeconds(5));

        status.PauseReason.Should().BeNull();
        status.PausedSince.Should().BeNull();
        status.Pauses.Should().Be(1);
    }
}
