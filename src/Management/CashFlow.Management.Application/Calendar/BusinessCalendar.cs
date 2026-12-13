namespace CashFlow.Management.Application.Calendar;

/// <summary>
/// Converte o instante atual do <see cref="TimeProvider"/> para a data civil no fuso configurado. Às 23h59 em
/// São Paulo o UTC já está no dia seguinte; sem esta conversão um lançamento de "hoje" seria rejeitado como futuro.
/// </summary>
public sealed class BusinessCalendar : IBusinessCalendar
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public BusinessCalendar(TimeProvider timeProvider, BusinessCalendarOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _timeProvider = timeProvider;
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZoneId);
    }

    public DateOnly Today()
    {
        var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone);
        return DateOnly.FromDateTime(localNow.DateTime);
    }
}
