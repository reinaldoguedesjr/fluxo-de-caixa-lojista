using CashFlow.Consolidation.Domain.Balances;

namespace CashFlow.Consolidation.Application.Abstractions;

/// <summary>
/// O que o banco devolve para um período: só os dias que têm lançamentos, em ordem, e o saldo acumulado de todos os
/// dias anteriores ao início. Preencher os dias vazios e acumular dentro do período é trabalho da aplicação.
/// </summary>
public sealed record BalancePeriod(decimal OpeningBalance, IReadOnlyList<DailyBalance> Days);
