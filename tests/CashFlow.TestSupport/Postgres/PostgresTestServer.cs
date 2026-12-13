using Npgsql;
using Testcontainers.PostgreSql;

namespace CashFlow.TestSupport.Postgres;

/// <summary>
/// Um container PostgreSQL compartilhado por toda a execução de uma suíte. Cada teste cria o próprio banco com
/// <see cref="CreateDatabaseAsync"/>, o que dá isolamento total sem pagar o custo de um container por teste.
/// Não depende do xUnit: cada suíte o embrulha em uma fixture de assembly.
/// </summary>
public sealed class PostgresTestServer : IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithUsername("cashflow")
        .WithPassword("cashflow-tests")
        .WithDatabase("postgres")
        .Build();

    /// <summary>Connection string do banco administrativo, para criar e remover bancos de teste.</summary>
    public string AdminConnectionString => _container.GetConnectionString();

    public Task StartAsync(CancellationToken cancellationToken = default) => _container.StartAsync(cancellationToken);

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public async Task<string> CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);

        return new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = databaseName }.ConnectionString;
    }

    public async Task DropDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
