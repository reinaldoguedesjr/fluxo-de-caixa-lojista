using CashFlow.Management.Application.Calendar;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Domain.Entries;
using FluentValidation;

namespace CashFlow.Management.Application.Entries.RecordEntry;

/// <summary>
/// Validação de forma na borda da aplicação. Repete os limites de <see cref="EntryRules"/> para responder todos os
/// erros de uma vez; a entidade continua sendo a última linha de defesa. As condições <c>When</c> usam
/// <see cref="ApplyConditionTo.CurrentValidator"/> porque o padrão do FluentValidation as aplica a toda a cadeia,
/// o que desligaria o <c>NotNull</c> justamente quando o campo vem nulo.
/// </summary>
public sealed class RecordEntryValidator : AbstractValidator<RecordEntryCommand>
{
    public RecordEntryValidator(IBusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        RuleFor(command => command.Type)
            .NotEmpty().WithMessage("O tipo do lançamento é obrigatório.")
            .Must(type => EntryTypeParser.TryParse(type, out _))
            .When(command => !string.IsNullOrWhiteSpace(command.Type), ApplyConditionTo.CurrentValidator)
            .WithMessage("O tipo do lançamento deve ser Credit ou Debit.");

        RuleFor(command => command.Amount)
            .NotNull().WithMessage("O valor é obrigatório.")
            .GreaterThanOrEqualTo(EntryRules.MinAmount).WithMessage("O valor deve ser maior que zero.")
            .LessThanOrEqualTo(EntryRules.MaxAmount).WithMessage($"O valor não pode exceder {EntryRules.MaxAmount:0.00}.")
            .Must(amount => decimal.Round(amount!.Value, EntryRules.AmountScale, MidpointRounding.ToEven) == amount.Value)
            .When(command => command.Amount.HasValue, ApplyConditionTo.CurrentValidator)
            .WithMessage("O valor deve ter no máximo duas casas decimais.");

        RuleFor(command => command.Date)
            .NotNull().WithMessage("A data do lançamento é obrigatória.")
            .Must(date => date!.Value <= calendar.Today())
            .When(command => command.Date.HasValue, ApplyConditionTo.CurrentValidator)
            .WithMessage("A data do lançamento não pode ser futura.");

        RuleFor(command => command.Description)
            .Must(description => description!.Trim().Length <= EntryRules.MaxDescriptionLength)
            .When(command => !string.IsNullOrWhiteSpace(command.Description), ApplyConditionTo.CurrentValidator)
            .WithMessage($"A descrição deve ter no máximo {EntryRules.MaxDescriptionLength} caracteres.");
    }
}
