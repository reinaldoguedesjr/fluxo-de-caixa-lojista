using Microsoft.Extensions.Logging;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;

/// <summary>Mensagens de log da conexão e do canal, geradas em tempo de compilação.</summary>
public static partial class MessagingLog
{
    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Conectado ao RabbitMQ em {Host}:{Port} como '{ClientName}'.")]
    public static partial void Connected(ILogger logger, string host, int port, string clientName);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Warning, Message = "Falha ao conectar ao RabbitMQ em {Host}:{Port}; nova tentativa em {DelaySeconds:F1} s (falha consecutiva nº {Failures}).")]
    public static partial void ConnectFailed(ILogger logger, Exception exception, string host, int port, double delaySeconds, int failures);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Warning, Message = "Conexão com o RabbitMQ perdida: código {ReplyCode}, '{ReplyText}', iniciada por {Initiator}. Será reaberta na próxima publicação.")]
    public static partial void ConnectionLost(ILogger logger, int replyCode, string replyText, string initiator);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Information, Message = "Conexão com o RabbitMQ encerrada pela aplicação.")]
    public static partial void ConnectionClosed(ILogger logger);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Warning, Message = "Broker bloqueou a conexão: {Reason}. Publicações ficam suspensas até o desbloqueio.")]
    public static partial void ConnectionBlocked(ILogger logger, string reason);

    [LoggerMessage(EventId = 3006, Level = LogLevel.Information, Message = "Broker desbloqueou a conexão.")]
    public static partial void ConnectionUnblocked(ILogger logger);

    [LoggerMessage(EventId = 3007, Level = LogLevel.Warning, Message = "Conexão com o RabbitMQ descartada: {Reason}.")]
    public static partial void ConnectionReset(ILogger logger, string reason);

    [LoggerMessage(EventId = 3008, Level = LogLevel.Warning, Message = "Canal fechado pelo broker: código {ReplyCode}, '{ReplyText}'. Será recriado na próxima publicação.")]
    public static partial void ChannelClosedByBroker(ILogger logger, int replyCode, string replyText);

    [LoggerMessage(EventId = 3009, Level = LogLevel.Warning, Message = "Mensagem {MessageId} devolvida pelo broker (sem fila para a routing key '{RoutingKey}'): código {ReplyCode}, '{ReplyText}'.")]
    public static partial void MessageReturned(ILogger logger, string? messageId, string routingKey, int replyCode, string replyText);
}
