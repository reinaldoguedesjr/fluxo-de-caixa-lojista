using CashFlow.Management.Application.Common;
using CashFlow.Management.Application.Entries.SearchEntries;

namespace CashFlow.UnitTests.Management.Application;

public sealed class SearchEntriesValidatorTests
{
    private readonly SearchEntriesValidator _validator = new();

    [Fact]
    public void Consulta_sem_filtros_usa_padroes_validos()
    {
        var query = new SearchEntriesQuery(null, null, null);

        _validator.Validate(query).IsValid.Should().BeTrue();
        query.Page.Should().Be(1);
        query.PageSize.Should().Be(50);
    }

    [Theory]
    [InlineData(0, 50, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, 201, "pageSize")]
    public void Paginacao_fora_dos_limites_aponta_o_campo(int page, int pageSize, string field)
    {
        var errors = _validator.Validate(new SearchEntriesQuery(null, null, null, page, pageSize)).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be(field);
    }

    [Fact]
    public void Tipo_desconhecido_aponta_o_campo_type()
    {
        var errors = _validator.Validate(new SearchEntriesQuery(null, null, "Transfer")).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("type");
    }

    [Fact]
    public void Periodo_invertido_aponta_o_campo_from()
    {
        var errors = _validator.Validate(new SearchEntriesQuery(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 1), null)).ToValidationErrors();

        errors.Should().ContainSingle().Which.Field.Should().Be("from");
    }

    [Fact]
    public void Periodo_de_um_unico_dia_e_valido()
    {
        var day = new DateOnly(2026, 12, 10);

        _validator.Validate(new SearchEntriesQuery(day, day, "credit")).IsValid.Should().BeTrue();
    }
}
