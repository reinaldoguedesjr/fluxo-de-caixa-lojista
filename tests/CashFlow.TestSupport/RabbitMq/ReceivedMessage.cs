using RabbitMQ.Client;

namespace CashFlow.TestSupport.RabbitMq;

/// <summary>Mensagem lida de uma fila pelo suporte de teste.</summary>
public sealed record ReceivedMessage(string RoutingKey, IReadOnlyBasicProperties Properties, string Body);
