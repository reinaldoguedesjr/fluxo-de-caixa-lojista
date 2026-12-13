using CashFlow.Management.Infrastructure.Persistence;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace CashFlow.IntegrationTests.Management;

public sealed class DatabaseMigratorTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task Cria_o_esquema_e_e_idempotente_ao_rodar_de_novo()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var databaseName = $"mig_{Guid.NewGuid():N}"[..20];
        var connectionString = await postgres.Server.CreateDatabaseAsync(databaseName, cancellationToken);
        var migrator = new DatabaseMigrator(connectionString, NullLogger<DatabaseMigrator>.Instance);

        try
        {
            migrator.Migrate();
            migrator.Migrate();

            await using var connection = new NpgsqlConnection(connectionString);
            var tables = await connection.QueryAsync<string>(
                "SELECT table_name FROM information_schema.tables WHERE table_schema = 'management' ORDER BY table_name");
            tables.Should().BeEquivalentTo("entries", "outbox_messages", "schema_versions");

            var appliedScripts = await connection.ExecuteScalarAsync<int>("SELECT count(*) FROM management.schema_versions");
            appliedScripts.Should().Be(1, "a segunda execução não deve reaplicar o script");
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
                .Select(_ => Task.Run(() => new DatabaseMigrator(connectionString, NullLogger<DatabaseMigrator>.Instance).Migrate(), cancellationToken))
                .ToArray();

            var act = () => Task.WhenAll(replicas);

            await act.Should().NotThrowAsync();
            await using var connection = new NpgsqlConnection(connectionString);
            (await connection.ExecuteScalarAsync<int>("SELECT count(*) FROM management.schema_versions")).Should().Be(1);
        }
        finally
        {
            await postgres.Server.DropDatabaseAsync(databaseName, cancellationToken);
        }
    }
}
