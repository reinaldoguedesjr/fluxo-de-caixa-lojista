using CashFlow.Consolidation.Domain.Entries;
using CashFlow.Consolidation.Domain.Exceptions;

namespace CashFlow.UnitTests.Consolidation.Domain;

public sealed class BalanceEntryTests
{
    private static readonly Guid EntryId = Guid.CreateVersion7();
    private static readonly DateOnly Date = new(2026, 12, 12);

    [Fact]
    public void Credito_contribui_so_para_os_creditos_do_dia()
    {
        var entry = BalanceEntry.Create(EntryId, EntryType.Credit, 1000.50m, Date);

        entry.CreditAmount.Should().Be(1000.50m);
        entry.DebitAmount.Should().Be(0m);
        entry.Date.Should().Be(Date);
        entry.EntryId.Should().Be(EntryId);
    }

    [Fact]
    public void Debito_contribui_so_para_os_debitos_do_dia()
    {
        var entry = BalanceEntry.Create(EntryId, EntryType.Debit, 300m, Date);

        entry.CreditAmount.Should().Be(0m);
        entry.DebitAmount.Should().Be(300m);
    }

    [Fact]
    public void Valor_com_zeros_a_mais_e_normalizado_para_duas_casas()
    {
        var entry = BalanceEntry.Create(EntryId, EntryType.Credit, 10.000m, Date);

        entry.Amount.Should().Be(10.00m);
        entry.Amount.Scale.Should().Be(2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10.001)]
    [InlineData(10_000_000_000_000_000.00)]
    public void Valor_fora_das_regras_e_mensagem_invalida_apontando_o_campo(decimal amount)
    {
        var act = () => BalanceEntry.Create(EntryId, EntryType.Credit, amount, Date);

        act.Should().Throw<BalanceEntryValidationException>().Which.Field.Should().Be("amount");
    }

    [Fact]
    public void Tipo_desconhecido_e_mensagem_invalida()
    {
        var act = () => BalanceEntry.Create(EntryId, (EntryType)42, 10m, Date);

        act.Should().Throw<BalanceEntryValidationException>().Which.Field.Should().Be("type");
    }

    [Fact]
    public void Identificador_vazio_e_mensagem_invalida()
    {
        var act = () => BalanceEntry.Create(Guid.Empty, EntryType.Credit, 10m, Date);

        act.Should().Throw<BalanceEntryValidationException>().Which.Field.Should().Be("entryId");
    }

    [Fact]
    public void Excecao_de_lancamento_e_uma_excecao_de_consolidacao()
    {
        var act = () => BalanceEntry.Create(EntryId, EntryType.Credit, 0m, Date);

        act.Should().Throw<ConsolidationException>("o consumidor classifica qualquer violação de invariante como poison");
    }
}
