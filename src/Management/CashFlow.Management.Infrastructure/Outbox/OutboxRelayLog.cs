using Microsoft.Extensions.Logging;

namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Mensagens de log do relay, geradas em tempo de compilação.</summary>
internal static partial class OutboxRelayLog
{
    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Relay da Outbox iniciado: lote {BatchSize}, lease {LeaseSeconds} s, polling {PollingMilliseconds} ms.")]
    public static partial void Started(ILogger logger, int batchSize, double leaseSeconds, double pollingMilliseconds);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning, Message = "Relay da Outbox desligado por configuração (Outbox:Relay:Enabled = false). Eventos ficarão pendentes.")]
    public static partial void Disabled(ILogger logger);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Warning, Message = "Mensagem {MessageId} ({MessageType}) devolvida pelo broker na tentativa {Attempts}; nova tentativa em {RetrySeconds} s.")]
    public static partial void MessageUnroutable(ILogger logger, Guid messageId, string messageType, int attempts, double retrySeconds);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "Lote da Outbox interrompido por {Kind} na mensagem {MessageId}: {Published} publicada(s) antes, {Released} devolvida(s) à fila de pendentes.")]
    public static partial void BatchInterrupted(ILogger logger, Exception exception, string kind, Guid messageId, int published, int released);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Warning, Message = "Relay da Outbox em pausa por {Reason}: retoma em {DelaySeconds:F1} s (pausa consecutiva nº {Count}).")]
    public static partial void Paused(ILogger logger, string reason, double delaySeconds, int count);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Information, Message = "Relay da Outbox retomou após pausa; {Published} mensagem(ns) publicada(s) nesta passada.")]
    public static partial void Resumed(ILogger logger, int published);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Error, Message = "Falha inesperada na passada do relay da Outbox; nova passada em {DelaySeconds:F1} s.")]
    public static partial void CycleFailed(ILogger logger, Exception exception, double delaySeconds);

    [LoggerMessage(EventId = 4008, Level = LogLevel.Information, Message = "Relay da Outbox encerrado.")]
    public static partial void Stopped(ILogger logger);

    [LoggerMessage(EventId = 4009, Level = LogLevel.Warning, Message = "Não foi possível medir o backlog da Outbox; nova amostra em {DelaySeconds:F0} s.")]
    public static partial void BacklogSampleFailed(ILogger logger, Exception exception, double delaySeconds);
}
