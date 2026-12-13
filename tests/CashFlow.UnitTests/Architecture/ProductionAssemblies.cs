using System.Reflection;

namespace CashFlow.UnitTests.Architecture;

/// <summary>
/// Assemblies de produção verificados pelos testes de arquitetura. Referenciar o <c>AssemblyMarker</c> de cada
/// projeto garante que todos estejam carregados antes das regras rodarem.
/// </summary>
internal static class ProductionAssemblies
{
    public static IReadOnlyList<Assembly> All { get; } =
    [
        typeof(BuildingBlocks.Messaging.RabbitMq.AssemblyMarker).Assembly,
        typeof(Management.Domain.AssemblyMarker).Assembly,
        typeof(Management.Application.AssemblyMarker).Assembly,
        typeof(Management.Infrastructure.AssemblyMarker).Assembly,
        typeof(Management.Api.AssemblyMarker).Assembly,
        typeof(Consolidation.Domain.AssemblyMarker).Assembly,
        typeof(Consolidation.Application.AssemblyMarker).Assembly,
        typeof(Consolidation.Infrastructure.AssemblyMarker).Assembly,
        typeof(Consolidation.Api.AssemblyMarker).Assembly,
        typeof(Consolidation.Worker.AssemblyMarker).Assembly,
    ];

    public static Assembly Named(string name) =>
        All.Single(assembly => assembly.GetName().Name == name);
}
