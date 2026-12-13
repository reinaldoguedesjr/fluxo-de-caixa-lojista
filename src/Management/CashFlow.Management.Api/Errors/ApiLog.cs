namespace CashFlow.Management.Api.Errors;

internal static partial class ApiLog
{
    [LoggerMessage(EventId = 2001, Level = LogLevel.Error, Message = "Erro não tratado ao processar a requisição.")]
    public static partial void UnexpectedError(ILogger logger, Exception exception);
}
