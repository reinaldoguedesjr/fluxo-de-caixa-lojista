using CashFlow.Management.Infrastructure.Outbox;

namespace CashFlow.UnitTests.Management.Infrastructure;

/// <summary>
/// Publisher roteirizado: cada chamada consome o próximo desfecho da fila; sem roteiro, publica com sucesso. Falhas por
/// mensagem (<see cref="FailFor"/>) servem aos testes concorrentes, em que a ordem das chamadas não é determinística.
/// </summary>
internal sealed class FakeOutboxPublisher : IOutboxPublisher
{
    private readonly Queue<PublishFailureKind?> _script = new();
    private readonly Dictionary<Guid, PublishFailureKind> _failures = [];
    private readonly Lock _lock = new();
    private int _inFlight;

    public List<Guid> Published { get; } = [];

    public bool IsBlocked { get; set; }

    public int MaxConcurrentPublishes { get; set; } = 1;

    /// <summary>Demora de cada publicação bem-sucedida; com ela os testes observam quantas ficam em voo ao mesmo tempo.</summary>
    public TimeSpan Latency { get; set; }

    public int MaxObservedInFlight { get; private set; }

    public FakeOutboxPublisher Then(PublishFailureKind? outcome)
    {
        _script.Enqueue(outcome);
        return this;
    }

    public FakeOutboxPublisher FailFor(Guid messageId, PublishFailureKind kind)
    {
        _failures[messageId] = kind;
        return this;
    }

    public async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        PublishFailureKind? outcome;
        lock (_lock)
        {
            outcome = _failures.TryGetValue(message.MessageId, out var scripted) ? scripted : _script.Count > 0 ? _script.Dequeue() : null;
        }

        if (outcome is { } failure)
        {
            throw new OutboxPublishException(failure, $"falha simulada: {failure}", new InvalidOperationException("detalhe"));
        }

        lock (_lock)
        {
            _inFlight++;
            MaxObservedInFlight = Math.Max(MaxObservedInFlight, _inFlight);
        }

        try
        {
            if (Latency > TimeSpan.Zero)
            {
                await Task.Delay(Latency, cancellationToken);
            }
        }
        finally
        {
            lock (_lock)
            {
                _inFlight--;
                Published.Add(message.MessageId);
            }
        }
    }
}
