using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Consolidation.Infrastructure.Persistence;
using CashFlow.Management.Infrastructure.Persistence;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace CashFlow.IntegrationTests.Persistence;

/// <summary>O mecanismo de migração compartilhado, exercitado com os scripts reais dos dois contextos.</summary>
public sealed class DatabaseMigratorTests(PostgresContainerFixture postgres)
{
    public static TheoryData<string, string[]> Targets => new()
    {
        { "management", ["entries", "outbox_messages", "schema_versions"] },
        { "consolidation", ["daily_balances", "processed_messages", "schema_versions"] },
    };

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task Cria_o_esquema_e_e_idempotente_ao_rodar_de_novo(string schema, string[] expectedTables)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = TargetFor(schema);
        var databaseName = $"mig_{Guid.NewGuid():N}"[..20];
        var connectionString = await postgres.Server.CreateDatabaseAsync(databaseName, cancellationToken);
        var migrator = new DatabaseMigrator(connectionString, target, NullLogger<DatabaseMigrator>.Instance);

        try
        {
            migrator.Migrate();
            migrator.Migrate();

            await using var connection = new NpgsqlConnection(connectionString);
            var tables = await connection.QueryAsync<string>(
                "SELECT table_name FROM information_schema.tables WHERE table_schema = @Schema ORDER BY table_name", new { Schema = schema });
            tables.Should().BeEquivalentTo(expectedTables);

            var appliedScripts = await connection.ExecuteScalarAsync<int>($"SELECT count(*) FROM {schema}.schema_versions");
            appliedScripts.Should().Be(ScriptCount(target), "a segunda execução não deve reaplicar nenhum script");
        }
        finally
        {
            await postgres.Server.DropDatabaseAsync(databaseName, cancellationToken);
        }
    }

    [Fact]
    public async Task Duas_replicas_migrando_ao_mesmo_tempo_nao_colidem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var databaseName = $"mig_{Guid.NewGuid():N}"[..20];
        var connectionString = await postgres.Server.CreateDatabaseAsync(databaseName, cancellationToken);

        try
        {
            var replicas = Enumerable.Range(0, 4)
                .Select(_ => Task.Run(() => new DatabaseMigrator(connectionString, ManagementMigrations.Target, NullLogger<DatabaseMigrator>.Instance).Migrate(), cancellationToken))
                .ToArray();

            var act = () => Task.WhenAll(replicas);

            await act.Should().NotThrowAsync();
            await using var connection = new NpgsqlConnection(connectionString);
            (await connection.ExecuteScalarAsync<int>("SELECT count(*) FROM management.schema_versions")).Should().Be(ScriptCount(ManagementMigrations.Target), "cada script é aplicado uma vez, por uma réplica só");
        }
        finally
        {
            await postgres.Server.DropDatabaseAsync(databaseName, cancellationToken);
        }
    }

    [Fact]
    public void Os_dois_contextos_usam_chaves_de_lock_distintas()
    {
        ManagementMigrations.Target.LockKey.Should().NotBe(ConsolidationMigrations.Target.LockKey, "no Compose os bancos podem compartilhar um servidor");
    }

    private static MigrationTarget TargetFor(string schema) =>
        schema == "management" ? ManagementMigrations.Target : ConsolidationMigrations.Target;

    /// <summary>Quantos scripts <c>.sql</c> o contexto embute; o journal deve ter exatamente uma linha por script.</summary>
    private static int ScriptCount(MigrationTarget target) =>
        target.ScriptsAssembly.GetManifestResourceNames().Count(name => name.EndsWith(".sql", StringComparison.Ordinal));
}
