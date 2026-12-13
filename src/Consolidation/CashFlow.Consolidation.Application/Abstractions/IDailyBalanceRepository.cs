using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.Consolidation.Application.Abstractions;

/// <summary>
/// Porta de persistência do saldo diário. A implementação garante o efeito único: inbox e UPSERT na mesma transação,
/// com a mensagem já vista deixando o saldo intocado (decisão D7). A aplicação nunca fala com o broker.
/// </summary>
public interface IDailyBalanceRepository
{
    /// <summary>
    /// Aplica o lançamento ao saldo do seu dia uma única vez por mensagem e por lançamento. Devolve
    /// <see cref="ConsolidationOutcome.AlreadyProcessed"/> sem alterar nada se a mensagem ou o lançamento já foram vistos.
    /// </summary>
    Task<ConsolidationOutcome> ApplyOnceAsync(Guid messageId, BalanceEntry entry, CancellationToken cancellationToken);

    /// <summary>Dias com lançamentos no intervalo fechado, em ordem, e o saldo acumulado antes de <paramref name="firstDate"/>.</summary>
    Task<BalancePeriod> GetPeriodAsync(DateOnly firstDate, DateOnly lastDate, CancellationToken cancellationToken);
}
