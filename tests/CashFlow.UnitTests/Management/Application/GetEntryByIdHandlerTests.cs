using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Entries.GetEntryById;
using CashFlow.Management.Domain.Entries;
using NSubstitute;

namespace CashFlow.UnitTests.Management.Application;

public sealed class GetEntryByIdHandlerTests
{
    private readonly IEntryRepository _repository = Substitute.For<IEntryRepository>();

    [Fact]
    public async Task Lancamento_existente_e_devolvido()
    {
        var entry = Entry.Restore(Guid.CreateVersion7(), EntryType.Debit, 42.10m, new DateOnly(2026, 12, 1), "luz", DateTimeOffset.UtcNow);
        _repository.GetByIdAsync(entry.Id, Arg.Any<CancellationToken>()).Returns(entry);

        var result = await new GetEntryByIdHandler(_repository).HandleAsync(new GetEntryByIdQuery(entry.Id), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo(new { entry.Id, Type = "Debit", Amount = 42.10m, entry.Date, Description = "luz" });
    }

    [Fact]
    public async Task Lancamento_inexistente_devolve_nao_encontrado()
    {
        var id = Guid.CreateVersion7();
        _repository.GetByIdAsync(id, Arg.Any<CancellationToken>()).Returns((Entry?)null);

        var result = await new GetEntryByIdHandler(_repository).HandleAsync(new GetEntryByIdQuery(id), TestContext.Current.CancellationToken);

        result.Status.Should().Be(ResultStatus.NotFound);
        result.Message.Should().Contain(id.ToString());
    }
}
