using DbUp;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;

/// <summary>
/// Aplica as migrações SQL embutidas com DbUp. Roda na inicialização de cada host e é idempotente: scripts já
/// aplicados ficam registrados em <c>&lt;esquema&gt;.schema_versions</c>. Um advisory lock do PostgreSQL serializa
/// réplicas que subam ao mesmo tempo, para que só uma execute os scripts e as outras encontrem o banco pronto.
/// </summary>
public sealed class DatabaseMigrator(string connectionString, MigrationTarget target, ILogger<DatabaseMigrator> logger)
{
    public void Migrate()
    {
        using var lockConnection = new NpgsqlConnection(connectionString);
        lockConnection.Open();

        using (var acquire = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", lockConnection))
        {
            acquire.Parameters.AddWithValue("key", target.LockKey);
            acquire.ExecuteNonQuery();
        }

        try
        {
            // O journal do DbUp mora no esquema do contexto; ele precisa existir antes do primeiro script.
            using (var schema = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS {target.Schema}", lockConnection))
            {
                schema.ExecuteNonQuery();
            }

            var upgrader = DeployChanges.To
                .PostgresqlDatabase(connectionString)
                .WithScriptsEmbeddedInAssembly(target.ScriptsAssembly, name => name.EndsWith(".sql", StringComparison.Ordinal))
                .JournalToPostgresqlTable(target.Schema, "schema_versions")
                .WithTransactionPerScript()
                .WithVariablesDisabled()
                .LogToNowhere()
                .Build();

            var result = upgrader.PerformUpgrade();
            if (!result.Successful)
            {
                throw new InvalidOperationException($"Falha ao aplicar as migrações do banco {target.DisplayName}.", result.Error);
            }

            var appliedScripts = result.Scripts.Count();
            MigrationLog.Applied(logger, target.DisplayName, appliedScripts);
        }
        finally
        {
            using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", lockConnection);
            release.Parameters.AddWithValue("key", target.LockKey);
            release.ExecuteNonQuery();
        }
    }
}
