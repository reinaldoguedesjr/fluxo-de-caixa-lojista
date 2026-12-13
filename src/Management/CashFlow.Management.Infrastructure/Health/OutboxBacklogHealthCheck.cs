using Dapper;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Health;

/// <summary>
/// Expõe o atraso da publicação: quantas mensagens aguardam e há quanto tempo a mais antiga espera. Nunca reporta
/// Unhealthy: backlog é degradação, não indisponibilidade; a gestão continua aceitando lançamentos.
/// </summary>
public sealed class OutboxBacklogHealthCheck(NpgsqlDataSource dataSource, IOptions<OutboxBacklogOptions> options, TimeProvider timeProvider) : IHealthCheck
{
    private const string Sql = """
        SELECT count(*) AS Pending, min(created_at) AS OldestCreatedAt
          FROM management.outbox_messages
         WHERE published_at IS NULL;
        """;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            var (pending, oldestCreatedAt) = await connection.QuerySingleAsync<(long Pending, DateTime? OldestCreatedAt)>(
                new CommandDefinition(Sql, cancellationToken: cancellationToken));

            var oldestPendingSeconds = oldestCreatedAt.HasValue
                ? Math.Max(0, (timeProvider.GetUtcNow() - new DateTimeOffset(DateTime.SpecifyKind(oldestCreatedAt.Value, DateTimeKind.Utc))).TotalSeconds)
                : 0d;

            var data = new Dictionary<string, object>
            {
                ["pendingMessages"] = pending,
                ["oldestPendingSeconds"] = Math.Round(oldestPendingSeconds, 1),
            };

            var limits = options.Value;
            var degraded = pending > limits.DegradedAfterPendingMessages || oldestPendingSeconds > limits.DegradedAfterOldestPendingSeconds;

            return degraded
                ? HealthCheckResult.Degraded("Outbox com atraso de publicação.", data: data)
                : HealthCheckResult.Healthy("Outbox em dia.", data);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return HealthCheckResult.Degraded("Não foi possível consultar a Outbox.", exception);
        }
    }
}
