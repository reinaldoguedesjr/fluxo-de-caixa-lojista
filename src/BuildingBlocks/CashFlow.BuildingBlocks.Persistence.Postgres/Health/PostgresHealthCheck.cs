using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace CashFlow.BuildingBlocks.Persistence.Postgres.Health;

/// <summary>
/// Prontidão de um host em relação ao próprio PostgreSQL: um <c>SELECT 1</c> pelo pool. Cada contexto o registra com
/// a tag de prontidão e o nome do seu banco; nenhum outro componente entra no <c>ready</c> por aqui (RNF-1). O prazo
/// vem do registro do check: estourado, o banco é dado como inacessível em vez de a sonda ficar esperando.
/// </summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource, string databaseDisplayName) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy($"PostgreSQL {databaseDisplayName} acessível.");
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy($"PostgreSQL {databaseDisplayName} inacessível.", exception);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy($"PostgreSQL {databaseDisplayName} não respondeu no prazo.", exception);
        }
    }
}
