namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>
/// Acesso à Outbox pelo relay. Reivindicar uma linha é marcá-la com um lease (<c>locked_until</c>) em vez de segurar a
/// transação durante a publicação: N réplicas dividem o trabalho e uma réplica morta libera suas linhas sozinha.
/// </summary>
public interface IOutboxStore
{
    /// <summary>Reivindica até <paramref name="batchSize"/> mensagens pendentes cujo lease expirou, em ordem de inserção.</summary>
    Task<IReadOnlyList<OutboxMessage>> ClaimAsync(int batchSize, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>Marca como publicadas, em um único comando, as linhas que o broker confirmou nesta passada.</summary>
    Task MarkPublishedAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>Registra o erro e agenda a próxima tentativa para depois de <paramref name="retryAfter"/>.</summary>
    Task RecordFailureAsync(long id, string errorDescription, TimeSpan retryAfter, CancellationToken cancellationToken);

    /// <summary>Devolve ao estado pendente linhas reivindicadas mas não tentadas, quando o lote é interrompido.</summary>
    Task ReleaseAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken);

    /// <summary>Quantas mensagens aguardam publicação e desde quando a mais antiga espera.</summary>
    Task<OutboxBacklog> GetBacklogAsync(CancellationToken cancellationToken);
}
