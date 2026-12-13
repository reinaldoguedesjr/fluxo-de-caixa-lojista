using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;

namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>
/// Máquina de estados da pausa do consumidor (proposta §4.3), sem IO: o serviço faz o cancelamento, o probe e a
/// retomada; aqui ficam as transições, a idempotência de <see cref="Trip"/> e a meia-abertura. Thread-safe: vários
/// handlers podem chamar <see cref="Trip"/> ao mesmo tempo e só o primeiro tem efeito.
/// </summary>
public sealed class ConsumerCircuit
{
    private readonly Lock _lock = new();
    private readonly Backoff _backoff;
    private readonly int _halfOpenSuccesses;
    private readonly TimeSpan _halfOpenStableWindow;

    private ConsumerState _state = ConsumerState.Connecting;
    private string? _pauseReason;
    private int _successesSinceResume;
    private DateTimeOffset _consumingSince;
    private bool _halfOpen;

    public ConsumerCircuit(ConsumerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _backoff = new Backoff(options.PauseInitialDelay, options.PauseMaxDelay);
        _halfOpenSuccesses = options.HalfOpenSuccesses;
        _halfOpenStableWindow = options.HalfOpenStableWindow;
    }

    public ConsumerState State
    {
        get
        {
            lock (_lock)
            {
                return _state;
            }
        }
    }

    public string? PauseReason
    {
        get
        {
            lock (_lock)
            {
                return _pauseReason;
            }
        }
    }

    /// <summary>Verdadeiro de <see cref="Trip"/> até a retomada: entregas que chegarem neste intervalo voltam à fila sem tocar o banco.</summary>
    public bool IsPaused => State is ConsumerState.Pausing or ConsumerState.Paused or ConsumerState.Resuming;

    /// <summary>Probes que falharam desde o último reset; zera só pela meia-abertura, não pela retomada.</summary>
    public int Failures
    {
        get
        {
            lock (_lock)
            {
                return _backoff.Failures;
            }
        }
    }

    /// <summary>Pede a pausa. Só a primeira chamada em <see cref="ConsumerState.Consuming"/> tem efeito e devolve verdadeiro.</summary>
    public bool Trip(string reason)
    {
        lock (_lock)
        {
            if (_state != ConsumerState.Consuming)
            {
                return false;
            }

            _state = ConsumerState.Pausing;
            _pauseReason = reason;
            return true;
        }
    }

    /// <summary>Consumo cancelado e handlers drenados. Devolve quanto esperar antes do primeiro probe.</summary>
    public TimeSpan MarkPaused()
    {
        lock (_lock)
        {
            _state = ConsumerState.Paused;
            return _backoff.Next();
        }
    }

    /// <summary>Probe falhou. Devolve quanto esperar antes do próximo.</summary>
    public TimeSpan ProbeFailed()
    {
        lock (_lock)
        {
            return _backoff.Next();
        }
    }

    public void MarkResuming()
    {
        lock (_lock)
        {
            _state = ConsumerState.Resuming;
        }
    }

    /// <summary>Consumo aberto. Se veio de uma pausa, entra em meia-abertura: o backoff só zera com estabilidade comprovada.</summary>
    public void MarkConsuming(DateTimeOffset now)
    {
        lock (_lock)
        {
            _state = ConsumerState.Consuming;
            _pauseReason = null;
            _consumingSince = now;
            _successesSinceResume = 0;
            _halfOpen = _backoff.Failures > 0;
        }
    }

    public void MarkConnecting()
    {
        lock (_lock)
        {
            _state = ConsumerState.Connecting;
        }
    }

    public void MarkStopped()
    {
        lock (_lock)
        {
            _state = ConsumerState.Stopped;
        }
    }

    /// <summary>Uma entrega terminou bem. Em meia-abertura, conta para o fechamento do circuito.</summary>
    public void RecordSuccess(DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!_halfOpen || _state != ConsumerState.Consuming)
            {
                return;
            }

            _successesSinceResume++;
            if (_successesSinceResume >= _halfOpenSuccesses || now - _consumingSince >= _halfOpenStableWindow)
            {
                _backoff.Reset();
                _halfOpen = false;
            }
        }
    }
}
