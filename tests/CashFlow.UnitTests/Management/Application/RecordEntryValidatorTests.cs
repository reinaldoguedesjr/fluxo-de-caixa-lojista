using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Entries.RecordEntry;
using CashFlow.Management.Domain.Entries;

namespace CashFlow.UnitTests.Management.Application;

/// <summary>Validação de forma na borda: cada erro aponta o campo em camelCase e a mensagem é em português.</summary>
public sealed class RecordEntryValidatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private readonly RecordEntryValidator _validator = new(new FixedBusinessCalendar(Today));

    [Fact]
    public void Comando_valido_passa_sem_erros()
    {
        var result = _validator.Validate(new RecordEntryCommand("Credit", 100.50m, Today, "venda"));

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("credit")]
    [InlineData("DEBIT")]
    [InlineData("Debit")]
    public void Tipo_e_aceito_sem_distinguir_maiusculas(string type)
    {
        _validator.Validate(new RecordEntryCommand(type, 1m, Today, null)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Transfer")]
    [InlineData("1")]
    public void Tipo_ausente_ou_desconhecido_aponta_o_campo_type(string? type)
    {
        var errors = _validator.Validate(new RecordEntryCommand(type, 1m, Today, null)).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("type");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(10.001)]
    public void Valor_invalido_aponta_o_campo_amount(double? amount)
    {
        var errors = _validator.Validate(new RecordEntryCommand("Credit", (decimal?)amount, Today, null)).ToValidationErrors();

        errors.Should().OnlyContain(error => error.Field == "amount").And.NotBeEmpty();
    }

    [Fact]
    public void Valor_acima_do_teto_aponta_o_campo_amount()
    {
        var errors = _validator.Validate(new RecordEntryCommand("Credit", EntryRules.MaxAmount + 0.01m, Today, null)).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("amount");
    }

    [Fact]
    public void Data_ausente_ou_futura_aponta_o_campo_date()
    {
        _validator.Validate(new RecordEntryCommand("Credit", 1m, null, null)).ToValidationErrors()
            .Should().ContainSingle().Which.Field.Should().Be("date");

        _validator.Validate(new RecordEntryCommand("Credit", 1m, Today.AddDays(1), null)).ToValidationErrors()
            .Should().ContainSingle().Which.Should().Be(new ValidationError("date", "A data do lançamento não pode ser futura."));
    }

    [Fact]
    public void Descricao_longa_aponta_o_campo_description()
    {
        var errors = _validator.Validate(new RecordEntryCommand("Credit", 1m, Today, new string('x', 201))).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("description");
    }

    [Fact]
    public void Todos_os_erros_sao_devolvidos_de_uma_vez()
    {
        var errors = _validator.Validate(new RecordEntryCommand(null, null, null, new string('x', 201))).ToValidationErrors();

        errors.Select(error => error.Field).Should().BeEquivalentTo("type", "amount", "date", "description");
    }
}
