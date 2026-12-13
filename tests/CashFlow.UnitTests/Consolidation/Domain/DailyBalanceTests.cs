using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Entries;

namespace CashFlow.UnitTests.Consolidation.Domain;

public sealed class DailyBalanceTests
{
    private static readonly DateOnly Date = new(2026, 12, 12);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Dia_vazio_tem_zeros_e_nao_tem_instante_de_consolidacao()
    {
        var balance = DailyBalance.Empty(Date);

        balance.TotalCredits.Should().Be(0m);
        balance.TotalDebits.Should().Be(0m);
        balance.EntriesCount.Should().Be(0);
        balance.NetAmount.Should().Be(0m);
        balance.ConsolidatedAt.Should().BeNull();
    }

    [Fact]
    public void Credito_de_1000_e_debito_de_300_resultam_em_liquido_700_e_dois_lancamentos()
    {
        var balance = DailyBalance.Empty(Date)
            .Apply(BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 1000m, Date), Now)
            .Apply(BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 300m, Date), Now.AddSeconds(1));

        balance.TotalCredits.Should().Be(1000m);
        balance.TotalDebits.Should().Be(300m);
        balance.NetAmount.Should().Be(700m, "CA-03");
        balance.EntriesCount.Should().Be(2);
        balance.ConsolidatedAt.Should().Be(Now.AddSeconds(1), "o instante é o da última aplicação");
    }

    [Fact]
    public void Mais_debitos_que_creditos_da_liquido_negativo()
    {
        var balance = DailyBalance.Empty(Date)
            .Apply(BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 100m, Date), Now)
            .Apply(BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 250.75m, Date), Now);

        balance.NetAmount.Should().Be(-150.75m, "CA-04");
    }

    [Fact]
    public void Aplicar_e_comutativo()
    {
        var credit = BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 10m, Date);
        var debit = BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 4m, Date);

        var creditFirst = DailyBalance.Empty(Date).Apply(credit, Now).Apply(debit, Now);
        var debitFirst = DailyBalance.Empty(Date).Apply(debit, Now).Apply(credit, Now);

        creditFirst.Should().BeEquivalentTo(debitFirst);
    }

    [Fact]
    public void Aplicar_nao_altera_o_saldo_original()
    {
        var original = DailyBalance.Empty(Date);

        original.Apply(BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 10m, Date), Now);

        original.EntriesCount.Should().Be(0);
    }

    [Fact]
    public void Lancamento_de_outro_dia_e_recusado()
    {
        var otherDay = BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 10m, Date.AddDays(1));

        var act = () => DailyBalance.Empty(Date).Apply(otherDay, Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Restore_recompoe_sem_recalcular()
    {
        var balance = DailyBalance.Restore(Date, 5m, 7m, 3, Now);

        balance.NetAmount.Should().Be(-2m);
        balance.EntriesCount.Should().Be(3);
        balance.ConsolidatedAt.Should().Be(Now);
    }
}
