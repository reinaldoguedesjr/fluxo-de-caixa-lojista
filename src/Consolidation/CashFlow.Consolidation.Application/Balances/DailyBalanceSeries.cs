using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Domain.Balances;

namespace CashFlow.Consolidation.Application.Balances;

/// <summary>
/// Monta a série de um período a partir do que o banco devolveu: um item por dia, dias sem lançamentos com zeros, e o
/// <c>closingBalance</c> acumulado a partir do saldo anterior ao período (ADR-0010). Um lançamento retroativo muda o
/// dia dele e, por construção, o acumulado de todos os dias seguintes (CA-05).
/// </summary>
public static class DailyBalanceSeries
{
    public static IReadOnlyList<DailyBalanceResponse> Build(DateOnly from, DateOnly to, BalancePeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        if (to < from)
        {
            throw new ArgumentException("A data final deve ser maior ou igual à data inicial.", nameof(to));
        }

        var byDate = period.Days.ToDictionary(day => day.Date);
        var items = new List<DailyBalanceResponse>(to.DayNumber - from.DayNumber + 1);
        var runningBalance = period.OpeningBalance;

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var balance = byDate.TryGetValue(date, out var stored) ? stored : DailyBalance.Empty(date);
            runningBalance += balance.NetAmount;
            items.Add(DailyBalanceResponse.From(balance, runningBalance));
        }

        return items;
    }
}
