using CashFlow.BuildingBlocks.Persistence.Postgres.Migrations;

namespace CashFlow.Management.Infrastructure.Persistence;

/// <summary>Scripts embutidos em <c>Persistence/Migrations</c> deste assembly, aplicados no esquema <c>management</c>.</summary>
public static class ManagementMigrations
{
    // Chave arbitrária e fixa; só precisa ser a mesma em todas as réplicas da gestão e diferente da consolidação.
    public static MigrationTarget Target { get; } = new("management", typeof(ManagementMigrations).Assembly, 7_462_001, "da gestão");
}
