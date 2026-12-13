using CashFlow.Management.Application.Calendar;

namespace CashFlow.UnitTests.Management.Application;

/// <summary>Calendário com data fixa para os testes não dependerem do relógio da máquina.</summary>
internal sealed class FixedBusinessCalendar(DateOnly today) : IBusinessCalendar
{
    public DateOnly Today() => today;
}
