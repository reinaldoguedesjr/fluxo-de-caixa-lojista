namespace CashFlow.Consolidation.Infrastructure.Persistence;

/// <summary>
/// Connection string completa do banco de consolidação, para quem precisa abrir conexões fora do pool do
/// <c>NpgsqlDataSource</c>. A connection string exposta pelo data source omite a senha de propósito; reconstruir uma
/// conexão a partir dela falharia na autenticação.
/// </summary>
/// <param name="ConnectionString">Connection string como configurada, com credenciais.</param>
public sealed record ConsolidationDatabase(string ConnectionString);
