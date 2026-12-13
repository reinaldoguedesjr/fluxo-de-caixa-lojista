using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Application.Entries.RecordEntry;
using CashFlow.Management.Domain.Entries;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace CashFlow.UnitTests.Management.Application;

public sealed class RecordEntryHandlerTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 1, 15, 0, TimeSpan.Zero);

    private readonly IEntryRepository _repository = Substitute.For<IEntryRepository>();
    private readonly ICorrelationContext _correlation = Substitute.For<ICorrelationContext>();
    private readonly RecordEntryHandler _handler;

    public RecordEntryHandlerTests()
    {
        var calendar = new FixedBusinessCalendar(Today);
        _correlation.CorrelationId.Returns("corr-123");
        _handler = new RecordEntryHandler(new RecordEntryValidator(calendar), _repository, calendar, _correlation, new FakeTimeProvider(Now));
    }

    [Fact]
    public async Task Comando_valido_grava_lancamento_e_evento_com_os_mesmos_valores()
    {
        var command = new RecordEntryCommand("debit", 250.75m, Today, " aluguel ");

        var result = await _handler.HandleAsync(command, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Type.Should().Be("Debit");
        result.Value.Amount.Should().Be(250.75m);
        result.Value.Date.Should().Be(Today);
        result.Value.Description.Should().Be("aluguel");
        result.Value.CreatedAt.Should().Be(Now);

        await _repository.Received(1).AddAsync(
            Arg.Is<Entry>(entry => entry.Id == result.Value.Id && entry.Type == EntryType.Debit && entry.Amount == 250.75m),
            Arg.Is<EntryRecordedV1>(integrationEvent =>
                integrationEvent.EntryId == result.Value.Id
                && integrationEvent.Type == "Debit"
                && integrationEvent.Amount == 250.75m
                && integrationEvent.EntryDate == Today
                && integrationEvent.OccurredAt == Now
                && integrationEvent.EventId != Guid.Empty
                && integrationEvent.EventId != integrationEvent.EntryId),
            "corr-123",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Comando_invalido_devolve_erros_e_nao_toca_o_repositorio()
    {
        var command = new RecordEntryCommand("Credit", -1m, Today.AddDays(1), null);

        var result = await _handler.HandleAsync(command, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ResultStatus.Invalid);
        result.Errors.Select(error => error.Field).Should().BeEquivalentTo("amount", "date");
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Falha_do_repositorio_propaga_e_nao_e_engolida()
    {
        _repository.AddAsync(default!, default!, default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("banco fora")));

        var act = () => _handler.HandleAsync(new RecordEntryCommand("Credit", 1m, Today, null), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("banco fora");
    }

    [Fact]
    public void Ler_valor_de_resultado_invalido_e_erro_de_programacao()
    {
        var result = ResultOf.Invalid<int>([new ValidationError("x", "y")]);

        var act = () => result.Value;

        act.Should().Throw<InvalidOperationException>();
    }
}
