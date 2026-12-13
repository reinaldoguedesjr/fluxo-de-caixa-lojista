using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;
using CashFlow.Management.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace CashFlow.TestSupport.Postgres;

/// <summary>
/// Recursos exclusivos de um teste: um banco da gestão e um da consolidação, recém-criados e migrados, como em
/// produção (ADR-0002: um banco por contexto). Ao descartar, os bancos são removidos.
/// </summary>
public sealed class IsolationScope : IAsyncDisposable
{
    private readonly PostgresTestServer _server;
    private readonly string _managementDatabase;
    private readonly string _consolidationDatabase;

    private IsolationScope(PostgresTestServer server, string managementDatabase, string managementConnectionString, string consolidationDatabase, string consolidationConnectionString)
    {
        _server = server;
        _managementDatabase = managementDatabase;
        _consolidationDatabase = consolidationDatabase;
        ManagementConnectionString = managementConnectionString;
        ConsolidationConnectionString = consolidationConnectionString;
        ManagementDataSource = NpgsqlDataSource.Create(managementConnectionString);
        ConsolidationDataSource = NpgsqlDataSource.Create(consolidationConnectionString);
    }

    public string ManagementConnectionString { get; }

    public NpgsqlDataSource ManagementDataSource { get; }

    public string ConsolidationConnectionString { get; }

    public NpgsqlDataSource ConsolidationDataSource { get; }

    public static async Task<IsolationScope> CreateAsync(PostgresTestServer server, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var suffix = Guid.NewGuid().ToString("N")[..15];
        var managementDatabase = $"mgmt_{suffix}";
        var consolidationDatabase = $"cons_{suffix}";

        var managementConnectionString = await server.CreateDatabaseAsync(managementDatabase, cancellationToken);
        var consolidationConnectionString = await server.CreateDatabaseAsync(consolidationDatabase, cancellationToken);
        Migrate(managementConnectionString, ManagementMigrations.Target);
        Migrate(consolidationConnectionString, global::CashFlow.Consolidation.Infrastructure.Persistence.ConsolidationMigrations.Target);

        return new IsolationScope(server, managementDatabase, managementConnectionString, consolidationDatabase, consolidationConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        await ManagementDataSource.DisposeAsync();
        await ConsolidationDataSource.DisposeAsync();
        await _server.DropDatabaseAsync(_managementDatabase);
        await _server.DropDatabaseAsync(_consolidationDatabase);
    }

    private static void Migrate(string connectionString, MigrationTarget target) =>
        new DatabaseMigrator(connectionString, target, NullLogger<DatabaseMigrator>.Instance).Migrate();
}
