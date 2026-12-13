using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.UnitTests.Consolidation.Application;

/// <summary>Repositório em memória com a mesma semântica de efeito único do real: unicidade por mensagem e por lançamento.</summary>
internal sealed class FakeDailyBalanceRepository : IDailyBalanceRepository
{
    private readonly HashSet<Guid> _messageIds = [];
    private readonly HashSet<Guid> _entryIds = [];

    public Dictionary<DateOnly, DailyBalance> Balances { get; } = [];

    public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    public Task<ConsolidationOutcome> ApplyOnceAsync(Guid messageId, BalanceEntry entry, CancellationToken cancellationToken)
    {
        if (_messageIds.Contains(messageId) || _entryIds.Contains(entry.EntryId))
        {
            return Task.FromResult(ConsolidationOutcome.AlreadyProcessed);
        }

        _messageIds.Add(messageId);
        _entryIds.Add(entry.EntryId);
        var current = Balances.TryGetValue(entry.Date, out var existing) ? existing : DailyBalance.Empty(entry.Date);
        Balances[entry.Date] = current.Apply(entry, Now);
        return Task.FromResult(ConsolidationOutcome.Applied);
    }

    public Task<BalancePeriod> GetPeriodAsync(DateOnly firstDate, DateOnly lastDate, CancellationToken cancellationToken)
    {
        var opening = Balances.Values.Where(balance => balance.Date < firstDate).Sum(balance => balance.NetAmount);
        var days = Balances.Values
            .Where(balance => balance.Date >= firstDate && balance.Date <= lastDate)
            .OrderBy(balance => balance.Date)
            .ToList();
        return Task.FromResult(new BalancePeriod(opening, days));
    }
}
