using CashFlow.BuildingBlocks.Hosting.Correlation;

namespace CashFlow.UnitTests.BuildingBlocks;

public sealed class CorrelationIdMiddlewareTests
{
    [Theory]
    [InlineData("pedido-42")]
    [InlineData("a1b2c3")]
    [InlineData("trace:0af7651916cd43dd8448eb211c80319c")]
    [InlineData("ns.app_1")]
    public void Valores_bem_formados_sao_mantidos(string requested)
    {
        CorrelationIdMiddleware.ResolveCorrelationId(requested).Should().Be(requested);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("com espaço")]
    [InlineData("quebra\nde linha")]
    [InlineData("{\"json\":1}")]
    [InlineData("acentuação")]
    public void Valores_ausentes_ou_suspeitos_sao_substituidos_por_um_guid(string? requested)
    {
        var resolved = CorrelationIdMiddleware.ResolveCorrelationId(requested);

        resolved.Should().NotBe(requested ?? string.Empty);
        Guid.TryParse(resolved, out var guid).Should().BeTrue();
        guid.Version.Should().Be(7);
    }

    [Fact]
    public void Valor_acima_de_64_caracteres_e_substituido()
    {
        var resolved = CorrelationIdMiddleware.ResolveCorrelationId(new string('a', 65));

        Guid.TryParse(resolved, out _).Should().BeTrue();
        CorrelationIdMiddleware.ResolveCorrelationId(new string('a', 64)).Should().HaveLength(64);
    }
}
