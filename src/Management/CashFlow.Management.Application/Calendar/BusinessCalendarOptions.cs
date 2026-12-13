namespace CashFlow.Management.Application.Calendar;

/// <summary>Configuração do fuso usado para decidir que dia é "hoje" (premissa P6). Seção <c>BusinessCalendar</c>.</summary>
public sealed class BusinessCalendarOptions
{
    public const string SectionName = "BusinessCalendar";

    /// <summary>Identificador IANA do fuso de negócio do lojista.</summary>
    public string TimeZoneId { get; set; } = "America/Sao_Paulo";
}
