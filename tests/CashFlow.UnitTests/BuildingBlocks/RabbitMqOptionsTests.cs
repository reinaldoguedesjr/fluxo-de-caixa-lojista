using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;

namespace CashFlow.UnitTests.BuildingBlocks;

public sealed class RabbitMqOptionsTests
{
    [Fact]
    public void Fabrica_de_conexao_desliga_a_recuperacao_automatica_e_aplica_os_parametros()
    {
        var options = new RabbitMqOptions
        {
            HostName = "broker",
            Port = 5673,
            UserName = "user",
            Password = "secret",
            VirtualHost = "/vh",
            ClientProvidedName = "management-api",
            Heartbeat = TimeSpan.FromSeconds(15),
            ConnectionTimeout = TimeSpan.FromSeconds(3),
        };

        var factory = options.CreateConnectionFactory();

        // Decisão D9: um único caminho de reconexão, o nosso. Dois mecanismos coexistindo após uma queda é o que se evita.
        factory.AutomaticRecoveryEnabled.Should().BeFalse();
        factory.TopologyRecoveryEnabled.Should().BeFalse();
        factory.HostName.Should().Be("broker");
        factory.Port.Should().Be(5673);
        factory.UserName.Should().Be("user");
        factory.Password.Should().Be("secret");
        factory.VirtualHost.Should().Be("/vh");
        factory.ClientProvidedName.Should().Be("management-api");
        factory.RequestedHeartbeat.Should().Be(TimeSpan.FromSeconds(15));
        factory.RequestedConnectionTimeout.Should().Be(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Padroes_sao_validos()
    {
        new RabbitMqOptions().IsValid().Should().BeTrue();
    }

    [Theory]
    [InlineData("", 5672, 10, 1, 30)]
    [InlineData("localhost", 0, 10, 1, 30)]
    [InlineData("localhost", 70000, 10, 1, 30)]
    [InlineData("localhost", 5672, 0, 1, 30)]
    [InlineData("localhost", 5672, 10, 0, 30)]
    [InlineData("localhost", 5672, 10, 5, 2)]
    public void Valores_incoerentes_sao_invalidos(string host, int port, int publishTimeoutSeconds, int reconnectInitialSeconds, int reconnectMaxSeconds)
    {
        var options = new RabbitMqOptions
        {
            HostName = host,
            Port = port,
            PublishTimeout = TimeSpan.FromSeconds(publishTimeoutSeconds),
            ReconnectInitialDelay = TimeSpan.FromSeconds(reconnectInitialSeconds),
            ReconnectMaxDelay = TimeSpan.FromSeconds(reconnectMaxSeconds),
        };

        options.IsValid().Should().BeFalse();
    }
}
