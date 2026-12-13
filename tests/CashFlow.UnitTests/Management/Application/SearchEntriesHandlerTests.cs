using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Entries.SearchEntries;
using CashFlow.Management.Domain.Entries;
using NSubstitute;

namespace CashFlow.UnitTests.Management.Application;

public sealed class SearchEntriesHandlerTests
{
    private readonly IEntryRepository _repository = Substitute.For<IEntryRepository>();
    private readonly SearchEntriesHandler _handler;

    public SearchEntriesHandlerTests()
    {
        _handler = new SearchEntriesHandler(new SearchEntriesValidator(), _repository);
    }

    [Fact]
    public async Task Traduz_filtros_para_criterios_e_mapeia_a_pagina()
    {
        var entry = Entry.Restore(Guid.CreateVersion7(), EntryType.Credit, 10m, new DateOnly(2026, 12, 5), null, DateTimeOffset.UtcNow);
        _repository.SearchAsync(Arg.Any<EntrySearchCriteria>(), Arg.Any<CancellationToken>())
            .Returns(new EntryPage([entry], 7));

        var query = new SearchEntriesQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), "credit", Page: 2, PageSize: 3);
        var result = await _handler.HandleAsync(query, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Items.Should().ContainSingle().Which.Id.Should().Be(entry.Id);
        result.Value.Page.Should().Be(2);
        result.Value.PageSize.Should().Be(3);
        result.Value.TotalCount.Should().Be(7);

        await _repository.Received(1).SearchAsync(
            Arg.Is<EntrySearchCriteria>(criteria =>
                criteria.From == query.From && criteria.To == query.To && criteria.Type == EntryType.Credit
                && criteria.Page == 2 && criteria.PageSize == 3 && criteria.Offset == 3),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Consulta_invalida_nao_chega_ao_repositorio()
    {
        var result = await _handler.HandleAsync(new SearchEntriesQuery(null, null, null, Page: 0), TestContext.Current.CancellationToken);

        result.Status.Should().Be(ResultStatus.Invalid);
        await _repository.DidNotReceiveWithAnyArgs().SearchAsync(default!, TestContext.Current.CancellationToken);
    }
}
