using CashFlow.Management.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace CashFlow.TestSupport.Postgres;

/// <summary>
/// Recursos exclusivos de um teste: um banco da gestão recém-criado e migrado. Ao descartar, o banco é removido.
/// Nas etapas seguintes o escopo passa a incluir o banco da consolidação e a topologia própria no broker.
/// </summary>
public sealed class IsolationScope : IAsyncDisposable
{
    private readonly PostgresTestServer _server;
    private readonly string _managementDatabase;

    private IsolationScope(PostgresTestServer server, string managementDatabase, string managementConnectionString)
    {
        _server = server;
        _managementDatabase = managementDatabase;
        ManagementConnectionString = managementConnectionString;
        ManagementDataSource = NpgsqlDataSource.Create(managementConnectionString);
    }

    public string ManagementConnectionString { get; }

    public NpgsqlDataSource ManagementDataSource { get; }

    public static async Task<IsolationScope> CreateAsync(PostgresTestServer server, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);

        var databaseName = $"mgmt_{Guid.NewGuid():N}"[..20];
        var connectionString = await server.CreateDatabaseAsync(databaseName, cancellationToken);
        new DatabaseMigrator(connectionString, NullLogger<DatabaseMigrator>.Instance).Migrate();

        return new IsolationScope(server, databaseName, connectionString);
    }

    public async ValueTask DisposeAsync()
    {
        await ManagementDataSource.DisposeAsync();
        await _server.DropDatabaseAsync(_managementDatabase);
    }
}
