using CashFlow.Consolidation.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// <c>SELECT 1</c> no banco de consolidação com timeout curto, em uma conexão fora do pool: um pool envenenado por
/// conexões mortas não pode decidir que o banco voltou (proposta §4.3, passo 5). Quando o probe passa, o pool é
/// limpo: as conexões que ficaram abertas durante a queda estão mortas e falhariam na primeira mensagem, disparando
/// uma segunda pausa desnecessária.
/// </summary>
public sealed class PostgresProbe(
    NpgsqlDataSource dataSource,
    ConsolidationDatabase database,
    IOptions<ConsumerOptions> options,
    ILogger<PostgresProbe> logger) : IInfrastructureProbe
{
    private readonly string _connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString)
    {
        Pooling = false,
        Timeout = Math.Max(1, (int)Math.Ceiling(options.Value.ProbeTimeout.TotalSeconds)),
        CommandTimeout = Math.Max(1, (int)Math.Ceiling(options.Value.ProbeTimeout.TotalSeconds)),
    }.ConnectionString;

    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.ProbeTimeout);
        try
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(timeout.Token);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(timeout.Token);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            ConsumerLog.ProbeError(logger, exception, exception.Message);
            return false;
        }

        dataSource.Clear();
        return true;
    }
}
