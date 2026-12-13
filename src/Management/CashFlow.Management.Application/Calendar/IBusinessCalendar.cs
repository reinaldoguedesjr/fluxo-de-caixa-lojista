namespace CashFlow.Management.Application.Calendar;

/// <summary>Responde que dia é hoje no fuso de negócio, para a regra de data futura não depender do relógio UTC do servidor.</summary>
public interface IBusinessCalendar
{
    DateOnly Today();
}
