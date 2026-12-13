using Microsoft.Extensions.Logging;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Mensagens de log do consumidor, geradas em tempo de compilação. EventIds 5001 a 5017.</summary>
internal static partial class ConsumerLog
{
    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Consumidor de '{Queue}' iniciado: prefetch {Prefetch}, dispatch {Dispatch}, consumer tag '{ConsumerTag}'.")]
    public static partial void Consuming(ILogger logger, string queue, int prefetch, int dispatch, string consumerTag);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Warning, Message = "Não foi possível abrir o consumo: {Reason}. Nova tentativa em {DelaySeconds:F1} s.")]
    public static partial void ConnectFailed(ILogger logger, Exception exception, string reason, double delaySeconds);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Canal do consumidor fechado: código {ReplyCode}, '{ReplyText}'. Entregas em voo serão reentregues pelo broker; o consumo será reaberto.")]
    public static partial void ChannelLost(ILogger logger, int replyCode, string replyText);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Warning, Message = "Consumo pausado: {Reason}. Handlers em voo drenados: {Drained}. Primeiro probe em {DelaySeconds:F1} s.")]
    public static partial void Paused(ILogger logger, string reason, bool drained, double delaySeconds);

    [LoggerMessage(EventId = 5005, Level = LogLevel.Warning, Message = "Probe da infraestrutura falhou (falha consecutiva nº {Failures}); próximo em {DelaySeconds:F1} s.")]
    public static partial void ProbeFailed(ILogger logger, int failures, double delaySeconds);

    [LoggerMessage(EventId = 5006, Level = LogLevel.Information, Message = "Consumo retomado após {PausedSeconds:F1} s em pausa; backoff em meia-abertura com {Failures} falha(s) acumulada(s).")]
    public static partial void Resumed(ILogger logger, double pausedSeconds, int failures);

    [LoggerMessage(EventId = 5007, Level = LogLevel.Debug, Message = "Mensagem {MessageId} aplicada ao dia {EntryDate} (lançamento {EntryId}, entrega nº {DeliveryCount}).")]
    public static partial void Applied(ILogger logger, string? messageId, DateOnly entryDate, Guid entryId, long deliveryCount);

    [LoggerMessage(EventId = 5008, Level = LogLevel.Information, Message = "Mensagem {MessageId} já processada; confirmada sem alterar o saldo (redelivered: {Redelivered}).")]
    public static partial void Duplicate(ILogger logger, string? messageId, bool redelivered);

    [LoggerMessage(EventId = 5009, Level = LogLevel.Error, Message = "Mensagem {MessageId} inválida, enviada à DLQ: {Reason}")]
    public static partial void Poison(ILogger logger, Exception exception, string? messageId, string reason);

    [LoggerMessage(EventId = 5010, Level = LogLevel.Warning, Message = "Falha transitória na mensagem {MessageId}; tentativa {Attempt} de {MaxAttempts} em {DelayMilliseconds:F0} ms.")]
    public static partial void Retrying(ILogger logger, Exception exception, string? messageId, int attempt, int maxAttempts, double delayMilliseconds);

    [LoggerMessage(EventId = 5011, Level = LogLevel.Error, Message = "Infraestrutura indisponível ao processar a mensagem {MessageId} (classificação {Kind}); devolvida à fila e consumo pausado.")]
    public static partial void InfrastructureFailure(ILogger logger, Exception exception, string? messageId, FailureKind kind);

    [LoggerMessage(EventId = 5012, Level = LogLevel.Debug, Message = "Mensagem {MessageId} devolvida à fila sem processar: consumo em pausa.")]
    public static partial void RequeuedWhilePaused(ILogger logger, string? messageId);

    [LoggerMessage(EventId = 5013, Level = LogLevel.Warning, Message = "Não foi possível enviar {Outcome} da entrega {DeliveryTag}: o canal fechou. O broker reentrega a mensagem.")]
    public static partial void AcknowledgementFailed(ILogger logger, Exception exception, DeliveryOutcome outcome, ulong deliveryTag);

    [LoggerMessage(EventId = 5014, Level = LogLevel.Information, Message = "Desligamento: consumo cancelado; aguardando até {TimeoutSeconds:F0} s pelos {InFlight} handler(s) em voo.")]
    public static partial void Stopping(ILogger logger, double timeoutSeconds, int inFlight);

    [LoggerMessage(EventId = 5015, Level = LogLevel.Information, Message = "Consumidor encerrado. Aplicadas {Applied}, duplicadas {Duplicates}, inválidas {Poison}, devolvidas {Requeued}.")]
    public static partial void Stopped(ILogger logger, long applied, long duplicates, long poison, long requeued);

    [LoggerMessage(EventId = 5016, Level = LogLevel.Warning, Message = "Mensagem {MessageId} abandonada sem ack nem nack porque o host está encerrando; o broker reentrega.")]
    public static partial void AbandonedOnShutdown(ILogger logger, string? messageId);

    [LoggerMessage(EventId = 5017, Level = LogLevel.Debug, Message = "Probe do banco de consolidação falhou: {Reason}")]
    public static partial void ProbeError(ILogger logger, Exception exception, string reason);
}
