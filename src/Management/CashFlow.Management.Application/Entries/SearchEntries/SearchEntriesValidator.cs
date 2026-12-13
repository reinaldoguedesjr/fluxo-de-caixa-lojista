using CashFlow.Management.Application.Common;
using FluentValidation;

namespace CashFlow.Management.Application.Entries.SearchEntries;

public sealed class SearchEntriesValidator : AbstractValidator<SearchEntriesQuery>
{
    public SearchEntriesValidator()
    {
        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("A página deve ser maior ou igual a 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, SearchEntriesQuery.MaxPageSize)
            .WithMessage($"O tamanho da página deve estar entre 1 e {SearchEntriesQuery.MaxPageSize}.");

        RuleFor(query => query.Type)
            .Must(type => EntryTypeParser.TryParse(type, out _))
            .When(query => !string.IsNullOrWhiteSpace(query.Type))
            .WithMessage("O tipo do lançamento deve ser Credit ou Debit.");

        RuleFor(query => query)
            .Must(query => query.From!.Value <= query.To!.Value)
            .When(query => query.From.HasValue && query.To.HasValue)
            .WithName("from")
            .WithMessage("A data inicial deve ser menor ou igual à data final.");
    }
}
