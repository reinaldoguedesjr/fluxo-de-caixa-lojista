namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Como o relay deve reagir a uma publicação que falhou (proposta §8.3 e §8.5).</summary>
public enum PublishFailureKind
{
    /// <summary>O broker devolveu a mensagem (<c>basic.return</c>): não há fila para a routing key. Falha isolada à mensagem; as demais seguem.</summary>
    Unroutable = 1,

    /// <summary>O broker recusou (<c>basic.nack</c>): fila cheia com <c>reject-publish</c> ou falha interna. Pausa o relay.</summary>
    Rejected = 2,

    /// <summary>Conexão bloqueada por alarme de memória ou disco, ou confirm que não chegou no prazo. Pausa o relay.</summary>
    Blocked = 3,

    /// <summary>Broker fora do ar ou conexão caída. Pausa o relay; a conexão reabre na próxima tentativa.</summary>
    Unavailable = 4,
}
