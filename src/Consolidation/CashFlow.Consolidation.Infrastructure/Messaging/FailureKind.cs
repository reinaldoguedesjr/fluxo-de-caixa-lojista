namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Classificação de uma falha ao processar uma entrega (proposta de mensageria §4.1).</summary>
public enum FailureKind
{
    /// <summary>A mensagem é inválida; repetir não muda o resultado. Vai para a DLQ.</summary>
    Poison,

    /// <summary>Falha passageira (timeout, deadlock, serialização). Nova tentativa em processo, com a entrega ainda em voo.</summary>
    Transient,

    /// <summary>A dependência está fora. A mensagem não é culpada: volta à fila e o consumo pausa até o probe passar.</summary>
    InfrastructureDown,
}
