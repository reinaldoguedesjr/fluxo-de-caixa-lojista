using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Common;

namespace CashFlow.Management.Application.Entries.GetEntryById;

public sealed class GetEntryByIdHandler(IEntryRepository repository)
{
    public async Task<Result<EntryResponse>> HandleAsync(GetEntryByIdQuery query, CancellationToken cancellationToken)
    {
        var entry = await repository.GetByIdAsync(query.Id, cancellationToken);
        return entry is null
            ? ResultOf.NotFound<EntryResponse>($"Lançamento {query.Id} não encontrado.")
            : ResultOf.Success(EntryResponse.FromEntry(entry));
    }
}
