using System.Net;
using System.Net.Sockets;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CashFlow.TestSupport.Postgres;

/// <summary>
/// Um container PostgreSQL compartilhado por toda a execução de uma suíte. Cada teste cria o próprio banco com
/// <see cref="CreateDatabaseAsync"/>, o que dá isolamento total sem pagar o custo de um container por teste.
/// Não depende do xUnit: cada suíte o embrulha em uma fixture de assembly.
/// </summary>
/// <remarks>
/// Com <paramref name="hostPort"/> informado, a porta do host é fixa e o container pode ser parado e religado
/// (<see cref="StopAsync"/>, <see cref="StartAsync"/>) sem que as connection strings já entregues mudem: é o que os
/// cenários de banco fora do ar (T7, T16, T17) precisam. Sem porta, o Docker escolhe uma aleatória.
/// </remarks>
public sealed class PostgresTestServer(int? hostPort = null) : IAsyncDisposable
{
    private const int ContainerPort = 5432;

    private readonly PostgreSqlContainer _container = Configure(new PostgreSqlBuilder("postgres:17-alpine")
            .WithUsername("cashflow")
            .WithPassword("cashflow-tests")
            .WithDatabase("postgres"), hostPort)
        .Build();

    /// <summary>Connection string do banco administrativo, para criar e remover bancos de teste.</summary>
    public string AdminConnectionString => _container.GetConnectionString();

    // Sem pool: após um StopAsync/StartAsync, conexões administrativas guardadas no pool estariam mortas.
    private string UnpooledAdminConnectionString => new NpgsqlConnectionStringBuilder(AdminConnectionString) { Pooling = false }.ConnectionString;

    public Task StartAsync(CancellationToken cancellationToken = default) => _container.StartAsync(cancellationToken);

    /// <summary>Para o container preservando o volume: conexões abertas caem e novas são recusadas até <see cref="StartAsync"/>.</summary>
    public Task StopAsync(CancellationToken cancellationToken = default) => _container.StopAsync(cancellationToken);

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Uma porta TCP livre no host, para um servidor que precise de porta fixa.</summary>
    public static int FreeHostPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async Task<string> CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(UnpooledAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);

        return new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = databaseName }.ConnectionString;
    }

    public async Task DropDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(UnpooledAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static PostgreSqlBuilder Configure(PostgreSqlBuilder builder, int? hostPort) =>
        hostPort is { } port ? builder.WithPortBinding(port, ContainerPort) : builder;
}
