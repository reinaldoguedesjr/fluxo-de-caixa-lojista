using System.Reflection;
using DbUp;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.Management.Infrastructure.Persistence;

/// <summary>
/// Aplica as migrações SQL embutidas com DbUp. Roda na inicialização de cada host e é idempotente: scripts já
/// aplicados ficam registrados em <c>management.schema_versions</c>. Um advisory lock do PostgreSQL serializa réplicas
/// que subam ao mesmo tempo, para que só uma execute os scripts e as outras encontrem o banco pronto.
/// </summary>
public sealed class DatabaseMigrator(string connectionString, ILogger<DatabaseMigrator> logger)
{
    // Chave arbitrária e fixa; só precisa ser a mesma em todas as réplicas da gestão.
    private const long MigrationLockKey = 7_462_001;

    public void Migrate()
    {
        using var lockConnection = new NpgsqlConnection(connectionString);
        lockConnection.Open();

        using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", lockConnection))
        {
            acquire.Parameters.AddWithValue("key", MigrationLockKey);
            acquire.ExecuteNonQuery();
        }

        try
        {
            // O journal do DbUp mora no esquema management; ele precisa existir antes do primeiro script.
            using (var schema = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS management", lockConnection))
            {
                schema.ExecuteNonQuery();
            }

            var upgrader = DeployChanges.To
                .PostgresqlDatabase(connectionString)
                .WithScriptsEmbeddedInAssembly(Assembly.GetExecutingAssembly(), name => name.EndsWith(".sql", StringComparison.Ordinal))
                .JournalToPostgresqlTable("management", "schema_versions")
                .WithTransactionPerScript()
                .WithVariablesDisabled()
                .LogToNowhere()
                .Build();

            var result = upgrader.PerformUpgrade();
            if (!result.Successful)
            {
                throw new InvalidOperationException("Falha ao aplicar as migrações do banco da gestão.", result.Error);
            }

            var appliedScripts = result.Scripts.Count();
            MigrationLog.Applied(logger, appliedScripts);
        }
        finally
        {
            using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", lockConnection);
            release.Parameters.AddWithValue("key", MigrationLockKey);
            release.ExecuteNonQuery();
        }
    }
}
