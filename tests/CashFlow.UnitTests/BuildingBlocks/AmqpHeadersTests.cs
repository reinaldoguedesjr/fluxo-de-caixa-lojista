using System.Text;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using RabbitMQ.Client;

namespace CashFlow.UnitTests.BuildingBlocks;

/// <summary>O <c>traceparent</c> vai como texto e volta como bytes; só o formato W3C é aceito.</summary>
public sealed class AmqpHeadersTests
{
    private const string ValidTraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public void Grava_e_le_o_traceparent_como_texto()
    {
        var properties = new BasicProperties();

        AmqpHeaders.SetTraceParent(properties, ValidTraceParent);

        properties.Headers.Should().ContainKey("traceparent");
        AmqpHeaders.GetTraceParent(properties).Should().Be(ValidTraceParent);
    }

    [Fact]
    public void Le_o_traceparent_entregue_como_bytes()
    {
        var properties = new BasicProperties { Headers = new Dictionary<string, object?> { ["traceparent"] = Encoding.UTF8.GetBytes(ValidTraceParent) } };

        AmqpHeaders.GetTraceParent(properties).Should().Be(ValidTraceParent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("lixo")]
    [InlineData("00-zz-yy-01")]
    public void Valor_fora_do_formato_w3c_e_descartado(string value)
    {
        var properties = new BasicProperties { Headers = new Dictionary<string, object?> { ["traceparent"] = value } };

        AmqpHeaders.GetTraceParent(properties).Should().BeNull();
    }

    [Fact]
    public void Sem_cabecalho_devolve_nulo_e_vazio_nao_e_gravado()
    {
        var properties = new BasicProperties();

        AmqpHeaders.SetTraceParent(properties, null);
        AmqpHeaders.SetTraceParent(properties, "   ");

        properties.Headers.Should().BeNull();
        AmqpHeaders.GetTraceParent(properties).Should().BeNull();
        AmqpHeaders.GetTraceParent(new BasicProperties { Headers = new Dictionary<string, object?> { ["traceparent"] = 42 } }).Should().BeNull();
    }
}
