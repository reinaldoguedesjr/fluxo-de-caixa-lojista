using CashFlow.BuildingBlocks.Messaging.RabbitMq.Diagnostics;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;

/// <summary>
/// Uma conexão por processo, aberta sob demanda e recriada quando cai. É o único caminho de reconexão (D9): a
/// recuperação automática da biblioteca fica desligada para que não existam dois mecanismos disputando após uma
/// queda. Entre falhas de conexão há backoff com jitter; dentro da janela de espera, <see cref="GetAsync"/> falha na
/// hora com <see cref="BrokerUnavailableException"/> em vez de bater no broker.
/// </summary>
public sealed class RabbitMqConnection : IAsyncDisposable
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqConnection> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly MessagingMetrics _metrics;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Backoff _backoff;

    private IConnection? _connection;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private volatile string? _blockedReason;
    private bool _disposed;

    public RabbitMqConnection(IOptions<RabbitMqOptions> options, MessagingMetrics metrics, ILogger<RabbitMqConnection> logger, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _metrics = metrics;
        _logger = logger;
        _timeProvider = timeProvider;
        _backoff = new Backoff(_options.ReconnectInitialDelay, _options.ReconnectMaxDelay);
    }

    public bool IsOpen => _connection is { IsOpen: true };

    /// <summary>Verdadeiro entre <c>connection.blocked</c> e <c>connection.unblocked</c>: o broker está em alarme de memória ou disco.</summary>
    public bool IsBlocked => _blockedReason is not null;

    public string? BlockedReason => _blockedReason;

    /// <summary>Devolve a conexão aberta, abrindo uma nova se preciso. Falha rápido dentro da janela de backoff.</summary>
    public async ValueTask<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } open)
        {
            return open;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connection is { IsOpen: true } reopened)
            {
                return reopened;
            }

            var now = _timeProvider.GetUtcNow();
            if (now < _retryAt)
            {
                throw new BrokerUnavailableException(
                    $"RabbitMQ em {_options.HostName}:{_options.Port} indisponível; próxima tentativa de conexão em {_retryAt:O}.",
                    _retryAt);
            }

            await DiscardConnectionAsync();
            try
            {
                var connection = await _options.CreateConnectionFactory().CreateConnectionAsync(cancellationToken);
                connection.ConnectionShutdownAsync += OnConnectionShutdownAsync;
                connection.ConnectionBlockedAsync += OnConnectionBlockedAsync;
                connection.ConnectionUnblockedAsync += OnConnectionUnblockedAsync;

                _connection = connection;
                _blockedReason = null;
                _backoff.Reset();
                _retryAt = DateTimeOffset.MinValue;
                _metrics.Connected();
                MessagingLog.Connected(_logger, _options.HostName, _options.Port, _options.ClientProvidedName);
                return connection;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                var delay = _backoff.Next();
                _retryAt = now + delay;
                MessagingLog.ConnectFailed(_logger, exception, _options.HostName, _options.Port, delay.TotalSeconds, _backoff.Failures);
                throw new BrokerUnavailableException(
                    $"Falha ao conectar ao RabbitMQ em {_options.HostName}:{_options.Port}.",
                    _retryAt,
                    exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Descarta a conexão atual sem esperar o broker responder. Usado quando um publish não recebeu confirm no prazo:
    /// com a conexão bloqueada por alarme, até o fechamento ordenado ficaria pendurado.
    /// </summary>
    public async Task ResetAsync(string reason)
    {
        await _gate.WaitAsync();
        try
        {
            if (_connection is null)
            {
                return;
            }

            MessagingLog.ConnectionReset(_logger, reason);
            await AbortAsync(_connection);
            _connection = null;
            _blockedReason = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _gate.WaitAsync();
        try
        {
            _disposed = true;
            await DiscardConnectionAsync();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private Task OnConnectionShutdownAsync(object sender, ShutdownEventArgs args)
    {
        _metrics.Disconnected();
        if (args.ReplyCode == Constants.ReplySuccess && args.Initiator == ShutdownInitiator.Application)
        {
            MessagingLog.ConnectionClosed(_logger);
        }
        else
        {
            MessagingLog.ConnectionLost(_logger, args.ReplyCode, args.ReplyText, args.Initiator.ToString());
        }

        return Task.CompletedTask;
    }

    private Task OnConnectionBlockedAsync(object sender, ConnectionBlockedEventArgs args)
    {
        _blockedReason = args.Reason ?? "motivo não informado";
        _metrics.ConnectionBlocked();
        MessagingLog.ConnectionBlocked(_logger, _blockedReason);
        return Task.CompletedTask;
    }

    private Task OnConnectionUnblockedAsync(object sender, AsyncEventArgs args)
    {
        _blockedReason = null;
        MessagingLog.ConnectionUnblocked(_logger);
        return Task.CompletedTask;
    }

    private async Task DiscardConnectionAsync()
    {
        if (_connection is null)
        {
            return;
        }

        var connection = _connection;
        _connection = null;
        _blockedReason = null;
        await AbortAsync(connection);
    }

    private static async Task AbortAsync(IConnection connection)
    {
        try
        {
            // abort: não espera close-ok; o broker pode estar fora ou bloqueado.
            await connection.CloseAsync(Constants.ReplySuccess, "Conexão descartada pela aplicação.", TimeSpan.FromSeconds(2), abort: true);
        }
        catch (Exception exception) when (exception is AlreadyClosedException or OperationInterruptedException or IOException or ObjectDisposedException or TimeoutException)
        {
            // Já estava fechada ou o par não responde: nada mais a fazer.
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}
