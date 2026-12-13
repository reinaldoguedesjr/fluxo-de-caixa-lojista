using System.Reflection;

namespace CashFlow.UnitTests.Architecture;

/// <summary>
/// Assemblies de produção verificados pelos testes de arquitetura. Referenciar o <c>AssemblyMarker</c> de cada
/// projeto garante que todos estejam carregados antes das regras rodarem. Os nomes são qualificados com
/// <c>global::</c> porque as pastas de teste <c>Management</c> e <c>Consolidation</c> criam namespaces homônimos.
/// </summary>
internal static class ProductionAssemblies
{
    public static IReadOnlyList<Assembly> All { get; } =
    [
        typeof(global::CashFlow.BuildingBlocks.Hosting.AssemblyMarker).Assembly,
        typeof(global::CashFlow.BuildingBlocks.Messaging.RabbitMq.AssemblyMarker).Assembly,
        typeof(global::CashFlow.BuildingBlocks.Persistence.Postgres.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Management.Domain.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Management.Application.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Management.Infrastructure.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Management.Api.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Consolidation.Domain.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Consolidation.Application.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Consolidation.Infrastructure.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Consolidation.Api.AssemblyMarker).Assembly,
        typeof(global::CashFlow.Consolidation.Worker.AssemblyMarker).Assembly,
    ];

    public static Assembly Named(string name) =>
        All.Single(assembly => assembly.GetName().Name == name);
}
