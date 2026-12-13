using CashFlow.TestSupport.RabbitMq;

namespace CashFlow.IntegrationTests;

/// <summary>Fixture de assembly: um broker RabbitMQ com as definições do deploy para toda a suíte.</summary>
public sealed class RabbitMqContainerFixture : IAsyncLifetime
{
    public RabbitMqTestServer Broker { get; } = new();

    public async ValueTask InitializeAsync() => await Broker.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await Broker.DisposeAsync();
}
