namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Porta do relay para o transporte. Retornar sem exceção significa que o broker confirmou a mensagem.</summary>
public interface IOutboxPublisher
{
    /// <summary>Verdadeiro enquanto o broker mantém a conexão bloqueada; o relay não reivindica linhas nesse estado.</summary>
    bool IsBlocked { get; }

    /// <summary>Quantas publicações o transporte aceita em voo ao mesmo tempo; o relay usa como grau de paralelismo do lote.</summary>
    int MaxConcurrentPublishes { get; }

    /// <exception cref="OutboxPublishException">Quando o broker devolve, recusa, bloqueia ou está indisponível.</exception>
    Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken);
}
