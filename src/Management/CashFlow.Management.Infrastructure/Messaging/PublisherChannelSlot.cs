using RabbitMQ.Client;

namespace CashFlow.Management.Infrastructure.Messaging;

/// <summary>
/// Uma vaga do pool de canais do publisher (ADR-0014). Quem retira a vaga da fila é o único a usar o canal dela até
/// devolvê-la; o canal nasce sob demanda e é descartado quando a conexão cai.
/// </summary>
internal sealed class PublisherChannelSlot
{
    public IChannel? Channel { get; set; }
}
