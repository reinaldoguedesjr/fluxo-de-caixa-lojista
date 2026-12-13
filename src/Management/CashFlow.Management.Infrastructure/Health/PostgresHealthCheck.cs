using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Health;

/// <summary>Prontidão da gestão: só depende do próprio PostgreSQL. Broker fora do ar não derruba o <c>ready</c> (RNF-1).</summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy("PostgreSQL da gestão acessível.");
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL da gestão inacessível.", exception);
        }
    }
}
