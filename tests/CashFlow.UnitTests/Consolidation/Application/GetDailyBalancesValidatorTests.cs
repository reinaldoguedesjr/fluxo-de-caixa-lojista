using CashFlow.Consolidation.Application.Balances.GetDailyBalances;
using CashFlow.Consolidation.Application.Common;

namespace CashFlow.UnitTests.Consolidation.Application;

public sealed class GetDailyBalancesValidatorTests
{
    private static readonly DateOnly From = new(2026, 1, 1);
    private readonly GetDailyBalancesValidator _validator = new();

    [Fact]
    public void Periodo_de_um_dia_e_valido()
    {
        _validator.Validate(new GetDailyBalancesQuery(From, From)).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Periodo_de_366_dias_e_valido_e_de_367_nao()
    {
        _validator.Validate(new GetDailyBalancesQuery(From, From.AddDays(365))).IsValid.Should().BeTrue("366 dias inclusive");

        var tooLong = _validator.Validate(new GetDailyBalancesQuery(From, From.AddDays(366)));

        tooLong.IsValid.Should().BeFalse();
        tooLong.ToValidationErrors().Should().ContainSingle().Which.Field.Should().Be("to");
    }

    [Fact]
    public void Datas_ausentes_sao_apontadas_cada_uma_no_seu_campo()
    {
        var errors = _validator.Validate(new GetDailyBalancesQuery(null, null)).ToValidationErrors();

        errors.Select(error => error.Field).Should().BeEquivalentTo("from", "to");
    }

    [Fact]
    public void Inicio_depois_do_fim_e_invalido_no_campo_from()
    {
        var errors = _validator.Validate(new GetDailyBalancesQuery(From.AddDays(1), From)).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("from");
    }
}
