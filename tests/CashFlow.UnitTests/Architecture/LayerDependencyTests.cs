using System.Reflection;
using NetArchTest.Rules;

namespace CashFlow.UnitTests.Architecture;

/// <summary>
/// Regras de dependência da Clean Architecture por contexto e de isolamento entre os dois sistemas.
/// As dependências apontam para dentro: Api e Worker → Infrastructure → Application → Domain. Os BuildingBlocks são
/// infraestrutura compartilhada: só Infrastructure e hosts os usam, e eles não conhecem nenhum contexto (ADR-0012).
/// </summary>
public sealed class LayerDependencyTests
{
    private const string Management = "CashFlow.Management";
    private const string Consolidation = "CashFlow.Consolidation";
    private const string Hosting = "CashFlow.BuildingBlocks.Hosting";
    private const string Messaging = "CashFlow.BuildingBlocks.Messaging.RabbitMq";
    private const string Persistence = "CashFlow.BuildingBlocks.Persistence.Postgres";

    private static readonly string[] BuildingBlocks = [Hosting, Messaging, Persistence];

    // Bibliotecas de infraestrutura que não podem vazar para o domínio.
    private static readonly string[] FrameworkDependencies =
    [
        "Dapper", "Npgsql", "DbUp", "RabbitMQ", "FluentValidation", "Microsoft.AspNetCore", "Microsoft.Extensions", "Serilog",
    ];

    // A camada de aplicação pode usar abstrações (Microsoft.Extensions.*, FluentValidation), mas não implementações.
    private static readonly string[] InfrastructureDependencies =
        ["Dapper", "Npgsql", "DbUp", "RabbitMQ", "Microsoft.AspNetCore", "Serilog", .. BuildingBlocks];

    public static TheoryData<string> Contexts => new() { Management, Consolidation };

    public static TheoryData<string> SharedBlocks => new() { Hosting, Messaging, Persistence };

    [Theory]
    [MemberData(nameof(Contexts))]
    public void Domain_nao_depende_de_outra_camada_nem_de_framework(string context)
    {
        var forbidden = new[] { $"{context}.Application", $"{context}.Infrastructure", $"{context}.Api", $"{context}.Worker" }
            .Concat(BuildingBlocks)
            .Concat(FrameworkDependencies)
            .ToArray();

        AssertNoDependency(Layer(context, "Domain"), forbidden);
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public void Application_nao_depende_de_infraestrutura_nem_de_hosts(string context)
    {
        var forbidden = new[] { $"{context}.Infrastructure", $"{context}.Api", $"{context}.Worker" }
            .Concat(InfrastructureDependencies)
            .ToArray();

        AssertNoDependency(Layer(context, "Application"), forbidden);
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public void Infrastructure_nao_depende_de_hosts(string context)
    {
        AssertNoDependency(Layer(context, "Infrastructure"), $"{context}.Api", $"{context}.Worker", Hosting);
    }

    [Fact]
    public void Contextos_nao_se_referenciam()
    {
        foreach (var layer in new[] { "Domain", "Application", "Infrastructure", "Api" })
        {
            AssertNoDependency(Layer(Management, layer), Consolidation);
            AssertNoDependency(Layer(Consolidation, layer), Management);
        }

        AssertNoDependency(Layer(Consolidation, "Worker"), Management);
    }

    [Theory]
    [MemberData(nameof(SharedBlocks))]
    public void Blocos_compartilhados_nao_conhecem_os_contextos(string block)
    {
        AssertNoDependency(ProductionAssemblies.Named(block), Management, Consolidation);
    }

    private static Assembly Layer(string context, string layer) => ProductionAssemblies.Named($"{context}.{layer}");

    private static void AssertNoDependency(Assembly assembly, params string[] forbidden)
    {
        Types.InAssembly(assembly).GetTypes().Should().NotBeEmpty("a regra precisa selecionar algum tipo para verificar");

        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();

        result.IsSuccessful.Should().BeTrue(
            "{0} não pode depender de {1}, mas estes tipos dependem: {2}",
            assembly.GetName().Name,
            string.Join(", ", forbidden),
            string.Join(", ", result.FailingTypeNames ?? []));
    }
}
