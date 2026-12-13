namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Estado do consumidor (proposta §4.3). Só <see cref="Consuming"/> é saudável.</summary>
public enum ConsumerState
{
    /// <summary>Sem canal aberto: subindo ou aguardando o broker voltar.</summary>
    Connecting,

    /// <summary>Recebendo e processando entregas.</summary>
    Consuming,

    /// <summary>Um handler detectou infraestrutura fora; o consumo está sendo cancelado e os handlers em voo, aguardados.</summary>
    Pausing,

    /// <summary>Sem consumo; probes com backoff decidem quando voltar.</summary>
    Paused,

    /// <summary>Probe passou; reabrindo o consumo.</summary>
    Resuming,

    /// <summary>Host encerrando.</summary>
    Stopped,
}
