namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Desfecho de cada mensagem de um lote do relay, decidido em paralelo e consolidado no banco ao final.</summary>
internal enum PublishOutcome
{
    /// <summary>O lote foi interrompido antes de a mensagem ser tentada; a linha volta às pendentes sem contar tentativa.</summary>
    NotAttempted = 0,
    Published,
    Unroutable,

    /// <summary>Falha do broker (nack, bloqueio, indisponível): registra o erro e pede pausa ao laço de hospedagem.</summary>
    Interrupted,
}
