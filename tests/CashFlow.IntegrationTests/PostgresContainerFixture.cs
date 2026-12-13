using CashFlow.TestSupport.Postgres;

namespace CashFlow.IntegrationTests;

/// <summary>Fixture de assembly: sobe o PostgreSQL uma vez e o derruba ao final da suíte.</summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    public PostgresTestServer Server { get; } = new();

    public async ValueTask InitializeAsync() => await Server.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}
