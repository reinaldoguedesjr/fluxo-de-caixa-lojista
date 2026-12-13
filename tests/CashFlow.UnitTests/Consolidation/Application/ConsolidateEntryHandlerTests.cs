using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Application.Contracts;
using CashFlow.Consolidation.Domain.Exceptions;

namespace CashFlow.UnitTests.Consolidation.Application;

public sealed class ConsolidateEntryHandlerTests
{
    private static readonly DateOnly Date = new(2026, 12, 12);
    private readonly FakeDailyBalanceRepository _repository = new();
    private readonly ConsolidateEntryHandler _handler;

    public ConsolidateEntryHandlerTests()
    {
        _handler = new ConsolidateEntryHandler(_repository);
    }

    [Fact]
    public async Task Evento_valido_e_aplicado_ao_dia_do_lancamento()
    {
        var outcome = await _handler.HandleAsync(Event(type: "Debit", amount: 300m), CancellationToken.None);

        outcome.Should().Be(ConsolidationOutcome.Applied);
        var balance = _repository.Balances[Date];
        balance.TotalDebits.Should().Be(300m);
        balance.EntriesCount.Should().Be(1);
    }

    [Fact]
    public async Task Mesmo_evento_duas_vezes_conta_uma_vez()
    {
        var integrationEvent = Event();

        await _handler.HandleAsync(integrationEvent, CancellationToken.None);
        var second = await _handler.HandleAsync(integrationEvent, CancellationToken.None);

        second.Should().Be(ConsolidationOutcome.AlreadyProcessed);
        _repository.Balances[Date].EntriesCount.Should().Be(1);
    }

    [Fact]
    public async Task Mesmo_lancamento_com_outro_id_de_evento_tambem_conta_uma_vez()
    {
        var first = Event();
        var republished = first with { EventId = Guid.CreateVersion7() };

        await _handler.HandleAsync(first, CancellationToken.None);
        var second = await _handler.HandleAsync(republished, CancellationToken.None);

        second.Should().Be(ConsolidationOutcome.AlreadyProcessed);
        _repository.Balances[Date].EntriesCount.Should().Be(1);
    }

    [Theory]
    [InlineData("credit")]
    [InlineData("Transfer")]
    [InlineData("1")]
    [InlineData("")]
    public async Task Tipo_fora_do_contrato_e_mensagem_invalida_e_nada_e_gravado(string type)
    {
        var act = () => _handler.HandleAsync(Event(type: type), CancellationToken.None);

        (await act.Should().ThrowAsync<BalanceEntryValidationException>()).Which.Field.Should().Be("type");
        _repository.Balances.Should().BeEmpty();
    }

    [Fact]
    public async Task Valor_invalido_e_mensagem_invalida_e_nada_e_gravado()
    {
        var act = () => _handler.HandleAsync(Event(amount: -5m), CancellationToken.None);

        (await act.Should().ThrowAsync<BalanceEntryValidationException>()).Which.Field.Should().Be("amount");
        _repository.Balances.Should().BeEmpty();
    }

    [Fact]
    public async Task Id_de_evento_vazio_e_mensagem_invalida()
    {
        var act = () => _handler.HandleAsync(Event() with { EventId = Guid.Empty }, CancellationToken.None);

        (await act.Should().ThrowAsync<BalanceEntryValidationException>()).Which.Field.Should().Be("eventId");
    }

    private static EntryRecordedV1 Event(string type = "Credit", decimal amount = 1000m) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), type, amount, Date, new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero));
}
