namespace CashFlow.BuildingBlocks.Messaging.RabbitMq;

/// <summary>
/// Referência estável ao assembly, usada pelos testes de arquitetura, pelo registro de dependências e, nos hosts,
/// como ponto de entrada tipado do <c>WebApplicationFactory</c> (<c>typeof(AssemblyMarker).Assembly</c>).
/// Não contém comportamento; não é estática porque argumentos de tipo genérico não podem ser.
/// </summary>
public sealed class AssemblyMarker
{
    private AssemblyMarker()
    {
    }
}
