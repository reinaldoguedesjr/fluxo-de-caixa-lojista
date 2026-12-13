using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Balances;
using CashFlow.Consolidation.Domain.Balances;

namespace CashFlow.UnitTests.Consolidation.Application;

public sealed class DailyBalanceSeriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Preenche_dias_vazios_com_zeros_e_acumula_a_partir_do_saldo_anterior()
    {
        var from = new DateOnly(2026, 12, 10);
        var to = new DateOnly(2026, 12, 13);
        var period = new BalancePeriod(
            OpeningBalance: 100m,
            Days:
            [
                DailyBalance.Restore(new DateOnly(2026, 12, 11), 50m, 20m, 2, Now),
                DailyBalance.Restore(new DateOnly(2026, 12, 13), 0m, 500m, 1, Now),
            ]);

        var series = DailyBalanceSeries.Build(from, to, period);

        series.Should().HaveCount(4);
        series.Select(item => item.Date).Should().ContainInOrder(from, from.AddDays(1), from.AddDays(2), to);

        series[0].Should().BeEquivalentTo(new { NetAmount = 0m, ClosingBalance = 100m, EntriesCount = 0, ConsolidatedAt = (DateTimeOffset?)null });
        series[1].Should().BeEquivalentTo(new { TotalCredits = 50m, TotalDebits = 20m, NetAmount = 30m, ClosingBalance = 130m, EntriesCount = 2, ConsolidatedAt = Now });
        series[2].Should().BeEquivalentTo(new { NetAmount = 0m, ClosingBalance = 130m, EntriesCount = 0 });
        series[3].Should().BeEquivalentTo(new { NetAmount = -500m, ClosingBalance = -370m, EntriesCount = 1 });
    }

    [Fact]
    public void Dia_unico_sem_lancamentos_devolve_zeros_com_o_acumulado_anterior()
    {
        var date = new DateOnly(2026, 12, 12);

        var series = DailyBalanceSeries.Build(date, date, new BalancePeriod(42m, []));

        series.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Date = date, NetAmount = 0m, ClosingBalance = 42m, ConsolidatedAt = (DateTimeOffset?)null });
    }

    [Fact]
    public void Periodo_invertido_e_erro_de_programacao()
    {
        var act = () => DailyBalanceSeries.Build(new DateOnly(2026, 12, 13), new DateOnly(2026, 12, 12), new BalancePeriod(0m, []));

        act.Should().Throw<ArgumentException>();
    }
}
