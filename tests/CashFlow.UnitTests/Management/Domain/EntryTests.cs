using CashFlow.Management.Domain.Entries;
using CashFlow.Management.Domain.Exceptions;

namespace CashFlow.UnitTests.Management.Domain;

/// <summary>Invariantes do lançamento: premissas P4, P5 e P7 do SDD.</summary>
public sealed class EntryTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 23, 30, 0, TimeSpan.FromHours(-3));

    [Theory]
    [InlineData(0.01)]
    [InlineData(1000.00)]
    public void Aceita_valores_dentro_dos_limites(decimal amount)
    {
        var entry = Entry.Record(EntryType.Credit, amount, Today, null, Today, Now);

        entry.Amount.Should().Be(amount);
    }

    [Fact]
    public void Aceita_exatamente_o_teto()
    {
        // Fora do Theory porque o teto não cabe em double sem perder precisão.
        var entry = Entry.Record(EntryType.Credit, EntryRules.MaxAmount, Today, null, Today, Now);

        entry.Amount.Should().Be(EntryRules.MaxAmount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    [InlineData(-1000)]
    public void Rejeita_valor_zero_ou_negativo(decimal amount)
    {
        var act = () => Entry.Record(EntryType.Debit, amount, Today, null, Today, Now);

        act.Should().Throw<EntryValidationException>()
            .Which.Field.Should().Be(EntryRules.AmountField);
    }

    [Fact]
    public void Rejeita_valor_acima_do_teto()
    {
        var act = () => Entry.Record(EntryType.Credit, EntryRules.MaxAmount + 0.01m, Today, null, Today, Now);

        act.Should().Throw<EntryValidationException>()
            .Which.Field.Should().Be(EntryRules.AmountField);
    }

    [Theory]
    [InlineData(10.001)]
    [InlineData(0.015)]
    [InlineData(99.999)]
    public void Rejeita_valor_com_mais_de_duas_casas_decimais(decimal amount)
    {
        var act = () => Entry.Record(EntryType.Credit, amount, Today, null, Today, Now);

        act.Should().Throw<EntryValidationException>()
            .WithMessage("*duas casas decimais*")
            .Which.Field.Should().Be(EntryRules.AmountField);
    }

    [Fact]
    public void Aceita_zeros_a_direita_e_normaliza_para_duas_casas()
    {
        var entry = Entry.Record(EntryType.Credit, 10.000m, Today, null, Today, Now);

        entry.Amount.Should().Be(10.00m);
        entry.Amount.Scale.Should().Be(2);
    }

    [Fact]
    public void Aceita_data_de_hoje_e_datas_passadas()
    {
        var today = Entry.Record(EntryType.Credit, 1m, Today, null, Today, Now);
        var longAgo = Entry.Record(EntryType.Credit, 1m, new DateOnly(1990, 1, 1), null, Today, Now);

        today.Date.Should().Be(Today);
        longAgo.Date.Should().Be(new DateOnly(1990, 1, 1));
    }

    [Fact]
    public void Rejeita_data_futura()
    {
        var act = () => Entry.Record(EntryType.Credit, 1m, Today.AddDays(1), null, Today, Now);

        act.Should().Throw<EntryValidationException>()
            .Which.Field.Should().Be(EntryRules.DateField);
    }

    [Fact]
    public void Aceita_descricao_no_limite_e_rejeita_acima()
    {
        var atLimit = new string('a', EntryRules.MaxDescriptionLength);
        var aboveLimit = new string('a', EntryRules.MaxDescriptionLength + 1);

        Entry.Record(EntryType.Credit, 1m, Today, atLimit, Today, Now).Description.Should().Be(atLimit);

        var act = () => Entry.Record(EntryType.Credit, 1m, Today, aboveLimit, Today, Now);
        act.Should().Throw<EntryValidationException>()
            .Which.Field.Should().Be(EntryRules.DescriptionField);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Descricao_vazia_vira_nula(string? description)
    {
        var entry = Entry.Record(EntryType.Credit, 1m, Today, description, Today, Now);

        entry.Description.Should().BeNull();
    }

    [Fact]
    public void Descricao_e_aparada_nas_pontas()
    {
        var entry = Entry.Record(EntryType.Credit, 1m, Today, "  venda balcão  ", Today, Now);

        entry.Description.Should().Be("venda balcão");
    }

    [Fact]
    public void Rejeita_tipo_fora_do_enum()
    {
        var act = () => Entry.Record((EntryType)99, 1m, Today, null, Today, Now);

        act.Should().Throw<EntryValidationException>()
            .Which.Field.Should().Be(EntryRules.TypeField);
    }

    [Fact]
    public void Gera_identificador_v7_e_registra_criacao_em_utc()
    {
        var entry = Entry.Record(EntryType.Debit, 50m, Today, null, Today, Now);

        entry.Id.Should().NotBeEmpty();
        entry.Id.Version.Should().Be(7);
        entry.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        entry.CreatedAt.Should().Be(Now);
    }

    [Fact]
    public void Instante_de_criacao_e_truncado_a_microssegundos_como_no_banco()
    {
        var withTicks = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero).AddTicks(1_234_567);

        var entry = Entry.Record(EntryType.Credit, 1m, Today, null, Today, withTicks);

        entry.CreatedAt.Should().Be(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero).AddTicks(1_234_560));
    }

    [Fact]
    public void Identificadores_crescem_com_o_tempo()
    {
        var first = Entry.Record(EntryType.Credit, 1m, Today, null, Today, Now);
        var second = Entry.Record(EntryType.Credit, 1m, Today, null, Today, Now.AddSeconds(1));

        string.CompareOrdinal(second.Id.ToString(), first.Id.ToString()).Should().BePositive();
    }

    [Fact]
    public void Restore_recompoe_sem_revalidar()
    {
        var id = Guid.CreateVersion7();

        // Valor com três casas não passaria em Record; Restore confia no que já foi gravado.
        var entry = Entry.Restore(id, EntryType.Debit, 1.234m, Today.AddDays(10), "x", Now);

        entry.Id.Should().Be(id);
        entry.Amount.Should().Be(1.234m);
        entry.Date.Should().Be(Today.AddDays(10));
    }
}
