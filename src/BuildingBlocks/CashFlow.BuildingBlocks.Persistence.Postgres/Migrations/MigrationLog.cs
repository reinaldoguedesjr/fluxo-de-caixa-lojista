using Microsoft.Extensions.Logging;

namespace CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;

/// <summary>Mensagens de log da migração, geradas em tempo de compilação para evitar alocação e formatação desnecessárias.</summary>
internal static partial class MigrationLog
{
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Migrações do banco {Database} aplicadas: {ScriptCount} script(s) novo(s).")]
    public static partial void Applied(ILogger logger, string database, int scriptCount);
}
