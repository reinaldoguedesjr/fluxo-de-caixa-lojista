using System.Net.Sockets;
using System.Text.Json;
using CashFlow.Consolidation.Domain.Exceptions;
using Npgsql;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Decide o que fazer com uma falha (proposta §4.1). A regra mais importante é a do commit ambíguo: uma conexão que
/// caiu entre o <c>COMMIT</c> enviado e a resposta é infraestrutura, nunca poison; na reentrega, a inbox decide.
/// Qualquer exceção que não se reconheça é tratada como transitória: errar para o lado de repetir é seguro, porque a
/// inbox absorve a repetição; errar para o lado da DLQ perderia um lançamento válido.
/// </summary>
public static class FailureClassifier
{
    // Classe 08: falha de conexão; 53: recurso insuficiente; 57P03: servidor subindo; 58: erro de sistema do servidor.
    private static readonly string[] InfrastructureSqlStatePrefixes = ["08", "53", "57P", "58"];

    // 40001: serialization_failure; 40P01: deadlock_detected; 57014: query_canceled (statement timeout).
    private static readonly string[] TransientSqlStates = ["40001", "40P01", "57014"];

    public static FailureKind Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            PoisonMessageException => FailureKind.Poison,
            ConsolidationException => FailureKind.Poison,
            JsonException => FailureKind.Poison,
            PostgresException postgres => ClassifyPostgres(postgres),
            NpgsqlException { InnerException: SocketException or IOException or TimeoutException } => FailureKind.InfrastructureDown,
            NpgsqlException npgsql when npgsql.IsTransient => FailureKind.Transient,
            NpgsqlException => FailureKind.InfrastructureDown,
            TimeoutException => FailureKind.Transient,
            SocketException => FailureKind.InfrastructureDown,
            AggregateException { InnerException: { } inner } => Classify(inner),
            _ => FailureKind.Transient,
        };
    }

    private static FailureKind ClassifyPostgres(PostgresException exception)
    {
        if (TransientSqlStates.Contains(exception.SqlState, StringComparer.Ordinal))
        {
            return FailureKind.Transient;
        }

        if (InfrastructureSqlStatePrefixes.Any(prefix => exception.SqlState.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return FailureKind.InfrastructureDown;
        }

        // Violação de unicidade (23505) não acontece aqui: a inbox usa ON CONFLICT DO NOTHING. Se acontecer, ou qualquer
        // outro erro de SQL, é um bug ou um esquema divergente; repetir com pausa dá tempo de corrigir sem perder a mensagem.
        return FailureKind.Transient;
    }
}
