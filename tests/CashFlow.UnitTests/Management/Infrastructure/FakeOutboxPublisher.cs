using CashFlow.Management.Infrastructure.Outbox;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>Publisher roteirizado: cada chamada consome o próximo desfecho da fila; sem roteiro, publica com sucesso.</summary>
internal sealed class FakeOutboxPublisher : IOutboxPublisher
{
    private readonly Queue<PublishFailureKind?> _script = new();

    public List<Guid> Published { get; } = [];

    public bool IsBlocked { get; set; }

    public FakeOutboxPublisher Then(PublishFailureKind? outcome)
    {
        _script.Enqueue(outcome);
        return this;
    }

    public Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var outcome = _script.Count > 0 ? _script.Dequeue() : null;
        if (outcome is { } failure)
        {
            throw new OutboxPublishException(failure, $"falha simulada: {failure}", new InvalidOperationException("detalhe"));
        }

        Published.Add(message.MessageId);
        return Task.CompletedTask;
    }
}
