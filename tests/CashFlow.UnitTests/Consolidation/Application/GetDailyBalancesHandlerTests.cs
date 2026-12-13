using CashFlow.Consolidation.Application.Balances.GetDailyBalance;
using CashFlow.Consolidation.Application.Balances.GetDailyBalances;
using CashFlow.Consolidation.Application.Common;
using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.UnitTests.Consolidation.Application;

public sealed class GetDailyBalancesHandlerTests
{
    private static readonly DateOnly Day1 = new(2026, 12, 10);
    private readonly FakeDailyBalanceRepository _repository = new();

    public GetDailyBalancesHandlerTests()
    {
        Seed(Day1, EntryType.Credit, 1000m);
        Seed(Day1, EntryType.Debit, 300m);
        Seed(Day1.AddDays(2), EntryType.Debit, 50m);
    }

    [Fact]
    public async Task Periodo_devolve_um_item_por_dia_com_o_acumulado_correndo()
    {
        var handler = new GetDailyBalancesHandler(new GetDailyBalancesValidator(), _repository);

        var result = await handler.HandleAsync(new GetDailyBalancesQuery(Day1.AddDays(1), Day1.AddDays(2)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Items.Should().HaveCount(2);
        result.Value.Items[0].Should().BeEquivalentTo(new { Date = Day1.AddDays(1), NetAmount = 0m, ClosingBalance = 700m });
        result.Value.Items[1].Should().BeEquivalentTo(new { Date = Day1.AddDays(2), NetAmount = -50m, ClosingBalance = 650m, EntriesCount = 1 });
    }

    [Fact]
    public async Task Periodo_invalido_devolve_erros_sem_consultar()
    {
        var handler = new GetDailyBalancesHandler(new GetDailyBalancesValidator(), _repository);

        var result = await handler.HandleAsync(new GetDailyBalancesQuery(Day1, null), CancellationToken.None);

        result.Status.Should().Be(ResultStatus.Invalid);
        result.Errors.Should().ContainSingle().Which.Field.Should().Be("to");
    }

    [Fact]
    public async Task Dia_unico_inclui_o_acumulado_dos_dias_anteriores()
    {
        var handler = new GetDailyBalanceHandler(_repository);

        var balance = await handler.HandleAsync(new GetDailyBalanceQuery(Day1.AddDays(2)), CancellationToken.None);

        balance.Should().BeEquivalentTo(new { TotalDebits = 50m, NetAmount = -50m, ClosingBalance = 650m, EntriesCount = 1, ConsolidatedAt = _repository.Now });
    }

    [Fact]
    public async Task Dia_sem_lancamentos_devolve_zeros_e_consolidated_at_nulo()
    {
        var handler = new GetDailyBalanceHandler(_repository);

        var balance = await handler.HandleAsync(new GetDailyBalanceQuery(Day1.AddDays(30)), CancellationToken.None);

        balance.Should().BeEquivalentTo(new { TotalCredits = 0m, TotalDebits = 0m, NetAmount = 0m, ClosingBalance = 650m, EntriesCount = 0, ConsolidatedAt = (DateTimeOffset?)null }, "CA-06");
    }

    private void Seed(DateOnly date, EntryType type, decimal amount) =>
        _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), type, amount, date), CancellationToken.None).GetAwaiter().GetResult();
}
