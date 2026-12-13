using CashFlow.Management.Application.Calendar;
using Microsoft.Extensions.Time.Testing;

namespace CashFlow.UnitTests.Management.Application;

/// <summary>Premissa P6: "hoje" é decidido no fuso de negócio, não em UTC.</summary>
public sealed class BusinessCalendarTests
{
    [Fact]
    public void As_23h59_em_sao_paulo_ainda_e_hoje_mesmo_com_utc_no_dia_seguinte()
    {
        // 2026-12-12 23:59 em São Paulo (UTC-3) é 2026-12-13 02:59 em UTC.
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 2, 59, 0, TimeSpan.Zero));
        var calendar = new BusinessCalendar(clock, new BusinessCalendarOptions { TimeZoneId = "America/Sao_Paulo" });

        calendar.Today().Should().Be(new DateOnly(2026, 12, 12));
    }

    [Fact]
    public void A_meia_noite_em_sao_paulo_o_dia_vira()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 3, 0, 0, TimeSpan.Zero));
        var calendar = new BusinessCalendar(clock, new BusinessCalendarOptions { TimeZoneId = "America/Sao_Paulo" });

        calendar.Today().Should().Be(new DateOnly(2026, 12, 13));
    }

    [Fact]
    public void Fuso_configuravel_muda_a_resposta()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 2, 59, 0, TimeSpan.Zero));
        var calendar = new BusinessCalendar(clock, new BusinessCalendarOptions { TimeZoneId = "UTC" });

        calendar.Today().Should().Be(new DateOnly(2026, 12, 13));
    }

    [Fact]
    public void Fuso_desconhecido_falha_na_construcao_e_nao_em_producao()
    {
        var act = () => new BusinessCalendar(TimeProvider.System, new BusinessCalendarOptions { TimeZoneId = "Marte/Olympus" });

        act.Should().Throw<TimeZoneNotFoundException>();
    }
}
