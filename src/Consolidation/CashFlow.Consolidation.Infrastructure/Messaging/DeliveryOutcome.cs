namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Desfecho de uma entrega; exatamente um por <c>delivery tag</c> (proposta §6.2, item 4).</summary>
public enum DeliveryOutcome
{
    /// <summary>Nenhum ack ou nack enviado: o host está encerrando e o broker reenfileira sozinho.</summary>
    None,

    /// <summary>Aplicada ou reconhecida como duplicata: <c>basic.ack</c>.</summary>
    Ack,

    /// <summary>Mensagem inválida: <c>basic.nack</c> sem requeue, direto para a DLQ.</summary>
    NackToDeadLetter,

    /// <summary>Infraestrutura fora ou pausa em curso: <c>basic.nack</c> com requeue, e o circuito é disparado.</summary>
    NackRequeue,
}
