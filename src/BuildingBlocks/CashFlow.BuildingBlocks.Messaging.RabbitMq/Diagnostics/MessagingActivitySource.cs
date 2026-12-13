using System.Diagnostics;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;

/// <summary>
/// Fonte dos spans de publicação e de consumo. Os hosts a assinam por <c>CashFlow.*</c>; sem assinante,
/// <c>StartActivity</c> devolve nulo e nada é alocado.
/// </summary>
public static class MessagingActivitySource
{
    public const string Name = "CashFlow.Messaging";

    public static ActivitySource Instance { get; } = new(Name);
}
