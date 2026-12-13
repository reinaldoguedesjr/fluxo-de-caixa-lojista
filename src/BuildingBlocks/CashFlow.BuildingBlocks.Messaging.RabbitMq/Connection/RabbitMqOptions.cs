using RabbitMQ.Client;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;

/// <summary>
/// Parâmetros de conexão e de publicação. A recuperação automática da biblioteca fica desligada por decisão D9: há um
/// único caminho de reconexão, manual e com backoff, em <see cref="RabbitMqConnection"/>.
/// </summary>
public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";

    public int Port { get; set; } = 5672;

    public string UserName { get; set; } = "cashflow";

    public string Password { get; set; } = string.Empty;

    public string VirtualHost { get; set; } = "/";

    /// <summary>Nome exibido na interface do broker; identifica o processo na demonstração e nos testes.</summary>
    public string ClientProvidedName { get; set; } = "cashflow";

    /// <summary>Tempo máximo esperando o confirm do broker. Conexão bloqueada por alarme não gera erro, só silêncio (§3.2).</summary>
    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Canais que o publisher mantém abertos, um por publicação em voo (ADR-0014). O guia do cliente .NET proíbe publicar
    /// em um mesmo canal a partir de mais de uma thread; a concorrência vem de canais distintos, nunca de um canal partilhado.
    /// Publicar e esperar o confirm uma mensagem por vez limita o relay a 1/latência do confirm (40 a 60 msg/s medidos).
    /// </summary>
    public int PublisherChannels { get; set; } = 8;

    /// <summary>Heartbeat curto detecta conexões mortas atrás de NAT mais rápido que o padrão de 60 s.</summary>
    public TimeSpan Heartbeat { get; set; } = TimeSpan.FromSeconds(30);

    public TimeSpan ConnectionTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Espera mínima entre tentativas de conexão após uma falha; dobra a cada falha até <see cref="ReconnectMaxDelay"/>.</summary>
    public TimeSpan ReconnectInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(HostName)
        && Port is > 0 and < 65536
        && !string.IsNullOrWhiteSpace(UserName)
        && !string.IsNullOrWhiteSpace(VirtualHost)
        && PublishTimeout > TimeSpan.Zero
        && PublisherChannels is > 0 and <= 64
        && Heartbeat > TimeSpan.Zero
        && ConnectionTimeout > TimeSpan.Zero
        && ReconnectInitialDelay > TimeSpan.Zero
        && ReconnectMaxDelay >= ReconnectInitialDelay;

    public ConnectionFactory CreateConnectionFactory() => new()
    {
        HostName = HostName,
        Port = Port,
        UserName = UserName,
        Password = Password,
        VirtualHost = VirtualHost,
        ClientProvidedName = ClientProvidedName,
        RequestedHeartbeat = Heartbeat,
        RequestedConnectionTimeout = ConnectionTimeout,
        AutomaticRecoveryEnabled = false,
        TopologyRecoveryEnabled = false,
    };
}
