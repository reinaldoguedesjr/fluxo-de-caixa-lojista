using System.Reflection;

namespace CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;

/// <summary>
/// O que distingue a migração de um contexto: o esquema onde o journal mora, o assembly com os scripts embutidos e a
/// chave do advisory lock que serializa réplicas subindo ao mesmo tempo. A chave só precisa ser a mesma em todas as
/// réplicas do mesmo contexto e diferente entre contextos que compartilhem um servidor.
/// </summary>
/// <param name="Schema">Esquema do contexto; criado se não existir, porque o journal do DbUp mora nele.</param>
/// <param name="ScriptsAssembly">Assembly cujos recursos <c>*.sql</c> embutidos são os scripts, aplicados em ordem de nome.</param>
/// <param name="LockKey">Chave do <c>pg_advisory_lock</c>.</param>
/// <param name="DisplayName">Nome do banco para logs e mensagens de erro, por exemplo "da gestão".</param>
public sealed record MigrationTarget(string Schema, Assembly ScriptsAssembly, long LockKey, string DisplayName);
