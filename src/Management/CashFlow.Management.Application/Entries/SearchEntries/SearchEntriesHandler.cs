using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Domain.Entries;
using FluentValidation;

namespace CashFlow.Management.Application.Entries.SearchEntries;

public sealed class SearchEntriesHandler(IValidator<SearchEntriesQuery> validator, IEntryRepository repository)
{
    public async Task<Result<PagedResponse<EntryResponse>>> HandleAsync(SearchEntriesQuery query, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultOf.Invalid<PagedResponse<EntryResponse>>(validation.ToValidationErrors());
        }

        EntryType? type = string.IsNullOrWhiteSpace(query.Type) ? null : EntryTypeParser.Parse(query.Type);
        var criteria = new EntrySearchCriteria(query.From, query.To, type, query.Page, query.PageSize);

        var page = await repository.SearchAsync(criteria, cancellationToken);
        var items = page.Items.Select(EntryResponse.FromEntry).ToList();

        return ResultOf.Success(new PagedResponse<EntryResponse>(items, query.Page, query.PageSize, page.TotalCount));
    }
}
