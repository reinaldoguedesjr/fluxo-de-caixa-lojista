using System.Net.Sockets;
using System.Text.Json;
using CashFlow.Consolidation.Domain.Exceptions;
using CashFlow.Consolidation.Infrastructure.Messaging;
using Npgsql;

namespace CashFlow.UnitTests.Consolidation.Infrastructure;

/// <summary>Tabela de classificação da proposta §4.1. A linha mais importante é a do commit ambíguo.</summary>
public sealed class FailureClassifierTests
{
    public static TheoryData<Exception, FailureKind> Casos() => new()
    {
        { new PoisonMessageException("tipo inválido"), FailureKind.Poison },
        { new BalanceEntryValidationException("amount", "valor inválido"), FailureKind.Poison },
        { new JsonException("JSON malformado"), FailureKind.Poison },
        { Postgres("40001"), FailureKind.Transient },
        { Postgres("40P01"), FailureKind.Transient },
        { Postgres("57014"), FailureKind.Transient },
        { Postgres("08006"), FailureKind.InfrastructureDown },
        { Postgres("53300"), FailureKind.InfrastructureDown },
        { Postgres("57P03"), FailureKind.InfrastructureDown },
        { Postgres("58P01"), FailureKind.InfrastructureDown },
        { Postgres("23505"), FailureKind.Transient },
        { Postgres("42P01"), FailureKind.Transient },
        { new NpgsqlException("conexão caiu", new IOException("fim do stream")), FailureKind.InfrastructureDown },
        { new NpgsqlException("conexão caiu", new SocketException((int)SocketError.ConnectionReset)), FailureKind.InfrastructureDown },
        { new NpgsqlException("sem resposta", new TimeoutException()), FailureKind.InfrastructureDown },
        { new NpgsqlException("falha genérica"), FailureKind.InfrastructureDown },
        { new TimeoutException("comando demorou"), FailureKind.Transient },
        { new SocketException((int)SocketError.ConnectionRefused), FailureKind.InfrastructureDown },
        { new AggregateException(new PoisonMessageException("dentro de um aggregate")), FailureKind.Poison },
        { new AggregateException(new NpgsqlException("x", new IOException())), FailureKind.InfrastructureDown },
        { new InvalidOperationException("desconhecida"), FailureKind.Transient },
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void Classifica_conforme_a_tabela(Exception exception, FailureKind expected) =>
        FailureClassifier.Classify(exception).Should().Be(expected);

    [Fact]
    public void Commit_ambiguo_nunca_e_poison()
    {
        // A conexão caiu depois do COMMIT ser enviado e antes da resposta: a mensagem pode ter sido aplicada ou não.
        // Só a reentrega e a inbox resolvem; mandar à DLQ perderia um lançamento válido.
        var ambiguous = new NpgsqlException("Exception while reading from stream", new IOException("Unable to read data from the transport connection"));

        FailureClassifier.Classify(ambiguous).Should().Be(FailureKind.InfrastructureDown);
    }

    [Fact]
    public void Excecao_nula_e_erro_de_programacao()
    {
        var act = () => FailureClassifier.Classify(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private static PostgresException Postgres(string sqlState) => new("erro simulado", "ERROR", "ERROR", sqlState);
}
