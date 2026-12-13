using CashFlow.Consolidation.Domain.Balances;
using FluentValidation;

namespace CashFlow.Consolidation.Application.Balances.GetDailyBalances;

public sealed class GetDailyBalancesValidator : AbstractValidator<GetDailyBalancesQuery>
{
    public GetDailyBalancesValidator()
    {
        RuleFor(query => query.From)
            .NotNull().WithMessage("A data inicial é obrigatória.");

        RuleFor(query => query.To)
            .NotNull().WithMessage("A data final é obrigatória.");

        RuleFor(query => query)
            .Must(query => query.From!.Value <= query.To!.Value)
            .When(query => query.From.HasValue && query.To.HasValue)
            .WithName("from")
            .WithMessage("A data inicial deve ser menor ou igual à data final.");

        RuleFor(query => query)
            .Must(query => query.To!.Value.DayNumber - query.From!.Value.DayNumber + 1 <= BalanceRules.MaxPeriodDays)
            .When(query => query.From.HasValue && query.To.HasValue && query.From.Value <= query.To.Value)
            .WithName("to")
            .WithMessage($"O período não pode exceder {BalanceRules.MaxPeriodDays} dias.");
    }
}
