using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;

namespace CashFlow.Consolidation.Infrastructure.Persistence;

/// <summary>Scripts embutidos em <c>Persistence/Migrations</c> deste assembly, aplicados no esquema <c>consolidation</c>.</summary>
public static class ConsolidationMigrations
{
    // Chave arbitrária e fixa; só precisa ser a mesma em todas as réplicas da consolidação e diferente da gestão.
    public static MigrationTarget Target { get; } = new("consolidation", typeof(ConsolidationMigrations).Assembly, 7_462_002, "da consolidação");
}
