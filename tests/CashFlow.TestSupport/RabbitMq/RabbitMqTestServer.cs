using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Connection;
using CashFlow.BuildingBlocks.Messaging.RabbitMq.Topology;
using CashFlow.Consolidation.Application.Contracts;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace CashFlow.TestSupport.RabbitMq;

/// <summary>
/// Um broker RabbitMQ 4 compartilhado por toda a suíte, subido com os mesmos <c>rabbitmq.conf</c> e
/// <c>definitions.json</c> do deploy (N8): os testes exercitam a policy real, não argumentos declarados só em teste.
/// Falhas são provocadas sem reiniciar o container (<c>rabbitmqctl stop_app</c>, alarme de memória), então a porta
/// mapeada não muda entre a queda e a volta.
/// </summary>
public sealed class RabbitMqTestServer : IAsyncDisposable
{
    public const string Image = "rabbitmq:4.1-management-alpine";

    /// <summary>Credencial de desenvolvimento definida em <c>deploy/rabbitmq/definitions.json</c>.</summary>
    public const string UserName = "cashflow";

    public const string Password = "cashflow-dev";

    private const int AmqpPort = 5672;
    private const int ManagementPort = 15672;

    private readonly RabbitMqContainer _container = new RabbitMqBuilder(Image)
        .WithUsername(UserName)
        .WithPassword(Password)
        // Sobrecarga arquivo-para-arquivo: a de (string, string) trata o destino como pasta e o broker ignoraria a configuração.
        .WithResourceMapping(new FileInfo(RepositoryRoot.Resolve("deploy/rabbitmq/rabbitmq.conf")), new FileInfo("/etc/rabbitmq/rabbitmq.conf"))
        .WithResourceMapping(new FileInfo(RepositoryRoot.Resolve("deploy/rabbitmq/definitions.json")), new FileInfo("/etc/rabbitmq/definitions.json"))
        .WithPortBinding(ManagementPort, assignRandomHostPort: true)
        .Build();

    private HttpClient? _managementClient;

    public string HostName => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(AmqpPort);

    public Uri ManagementBaseAddress => new($"http://{_container.Hostname}:{_container.GetMappedPublicPort(ManagementPort)}/");

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _container.StartAsync(cancellationToken);
        _managementClient = new HttpClient { BaseAddress = ManagementBaseAddress };
        _managementClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{UserName}:{Password}")));
        await EnsureDefinitionsImportedAsync(cancellationToken);
    }

    /// <summary>
    /// Falha cedo se o broker subiu sem as definições: um teste verde contra uma fila sem policy não provaria nada (N3).
    /// </summary>
    private async Task EnsureDefinitionsImportedAsync(CancellationToken cancellationToken)
    {
        var policies = await _container.ExecAsync(["rabbitmqctl", "list_policies", "--quiet"], cancellationToken);
        if (policies.ExitCode == 0 && policies.Stdout.Contains("consolidation-entry-recorded-work", StringComparison.Ordinal))
        {
            return;
        }

        var files = await _container.ExecAsync(["ls", "-la", "/etc/rabbitmq"], cancellationToken);
        var config = await _container.ExecAsync(["cat", "/etc/rabbitmq/rabbitmq.conf"], cancellationToken);
        var (stdout, stderr) = await _container.GetLogsAsync(ct: cancellationToken);
        var relevantLogs = string.Join(
            Environment.NewLine,
            (stdout + stderr).Split('\n')
                .Where(line => line.Contains("definition", StringComparison.OrdinalIgnoreCase) || line.Contains("config", StringComparison.OrdinalIgnoreCase))
                .TakeLast(15));
        throw new InvalidOperationException(
            "O broker de teste subiu sem a policy de deploy/rabbitmq/definitions.json." + Environment.NewLine
            + $"--- list_policies ({policies.ExitCode}): {policies.Stdout}{policies.Stderr}" + Environment.NewLine
            + $"--- /etc/rabbitmq: {files.Stdout}" + Environment.NewLine
            + $"--- rabbitmq.conf: {config.Stdout}{config.Stderr}" + Environment.NewLine
            + $"--- logs: {relevantLogs}");
    }

    public async ValueTask DisposeAsync()
    {
        _managementClient?.Dispose();
        await _container.DisposeAsync();
    }

    public RabbitMqOptions CreateOptions(string clientProvidedName, TimeSpan? publishTimeout = null) => new()
    {
        HostName = HostName,
        Port = Port,
        UserName = UserName,
        Password = Password,
        ClientProvidedName = clientProvidedName,
        PublishTimeout = publishTimeout ?? TimeSpan.FromSeconds(10),
        ReconnectInitialDelay = TimeSpan.FromMilliseconds(200),
        ReconnectMaxDelay = TimeSpan.FromSeconds(2),
    };

    /// <summary>Para a aplicação RabbitMQ mantendo o runtime Erlang e o container: conexões caem, porta permanece.</summary>
    public Task StopAppAsync(CancellationToken cancellationToken = default) => ExecAsync(cancellationToken, "rabbitmqctl", "stop_app");

    public async Task StartAppAsync(CancellationToken cancellationToken = default)
    {
        await ExecAsync(cancellationToken, "rabbitmqctl", "start_app");
        await ExecAsync(cancellationToken, "rabbitmqctl", "await_startup");
    }

    /// <summary>
    /// Alarme de memória: o broker bloqueia conexões que publicam, sem erro, até o alarme ser limpo. O monitor de memória
    /// do broker só aplica a marca na próxima verificação; o método espera o alarme constar em <c>rabbit_alarm:get_alarms()</c>,
    /// senão um relay rápido (pool de canais, ADR-0014) publica o lote inteiro antes do bloqueio e o teste mede outra coisa.
    /// </summary>
    public async Task TriggerMemoryAlarmAsync(CancellationToken cancellationToken = default)
    {
        await ExecAsync(cancellationToken, "rabbitmqctl", "set_vm_memory_high_watermark", "0.000001");
        await Eventually.TrueAsync(IsMemoryAlarmActiveAsync, TimeSpan.FromSeconds(30), "alarme de memória ativo no broker", cancellationToken);
    }

    public async Task ClearMemoryAlarmAsync(CancellationToken cancellationToken = default)
    {
        await ExecAsync(cancellationToken, "rabbitmqctl", "set_vm_memory_high_watermark", "0.6");
        await Eventually.TrueAsync(async token => !await IsMemoryAlarmActiveAsync(token), TimeSpan.FromSeconds(30), "alarme de memória limpo no broker", cancellationToken);
    }

    public async Task<bool> IsMemoryAlarmActiveAsync(CancellationToken cancellationToken = default)
    {
        var result = await _container.ExecAsync(["rabbitmqctl", "eval", "rabbit_alarm:get_alarms()."], cancellationToken);
        return result.ExitCode == 0 && result.Stdout.Contains("memory", StringComparison.Ordinal);
    }

    public Task CloseAllConnectionsAsync(string reason, CancellationToken cancellationToken = default) =>
        ExecAsync(cancellationToken, "rabbitmqctl", "close_all_connections", reason);

    /// <summary>Declara a topologia de produção e esvazia as duas filas. Chamado no início de cada teste que usa o broker.</summary>
    public async Task ResetTopologyAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await ConnectAsync("test-support-reset", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await CashFlowTopology.DeclareAsync(channel, cancellationToken);
        await channel.QueuePurgeAsync(CashFlowTopology.EntryRecordedQueue, cancellationToken);
        await channel.QueuePurgeAsync(CashFlowTopology.EntryRecordedDeadLetterQueue, cancellationToken);
    }

    public async Task<uint> GetMessageCountAsync(string queue, CancellationToken cancellationToken = default)
    {
        await using var connection = await ConnectAsync("test-support-count", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        return await channel.MessageCountAsync(queue, cancellationToken);
    }

    /// <summary>Retira até <paramref name="max"/> mensagens da fila (com ack), devolvendo propriedades e corpo.</summary>
    public async Task<IReadOnlyList<ReceivedMessage>> DrainAsync(string queue, int max, CancellationToken cancellationToken = default)
    {
        await using var connection = await ConnectAsync("test-support-drain", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        var received = new List<ReceivedMessage>();
        while (received.Count < max)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true, cancellationToken);
            if (result is null)
            {
                break;
            }

            received.Add(new ReceivedMessage(result.RoutingKey, result.BasicProperties, Encoding.UTF8.GetString(result.Body.Span)));
        }

        return received;
    }

    public Task<IConnection> ConnectAsync(string clientProvidedName, CancellationToken cancellationToken = default) =>
        CreateOptions(clientProvidedName).CreateConnectionFactory().CreateConnectionAsync(cancellationToken);

    /// <summary>Publica eventos no exchange de produção com confirms, como a gestão faz. Um canal para todo o lote.</summary>
    public async Task PublishAsync(IEnumerable<EntryRecordedV1> events, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);

        await using var connection = await ConnectAsync("test-support-publish", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        foreach (var integrationEvent in events)
        {
            await channel.BasicPublishAsync(
                CashFlowTopology.EventsExchange,
                CashFlowTopology.EntryRecordedRoutingKey,
                mandatory: true,
                TestEvents.Properties(integrationEvent.EventId),
                TestEvents.Body(integrationEvent),
                cancellationToken);
        }
    }

    public Task PublishAsync(EntryRecordedV1 integrationEvent, CancellationToken cancellationToken = default) =>
        PublishAsync([integrationEvent], cancellationToken);

    /// <summary>Publica uma mensagem com propriedades e corpo arbitrários, para forjar mensagens inválidas.</summary>
    public async Task PublishRawAsync(BasicProperties properties, byte[] body, CancellationToken cancellationToken = default)
    {
        await using var connection = await ConnectAsync("test-support-publish-raw", cancellationToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await channel.BasicPublishAsync(CashFlowTopology.EventsExchange, CashFlowTopology.EntryRecordedRoutingKey, mandatory: true, properties, body, cancellationToken);
    }

    /// <summary>Detalhes da fila pela API HTTP de gerenciamento, inclusive <c>effective_policy_definition</c>.</summary>
    public async Task<JsonNode> GetQueueAsync(string queue, CancellationToken cancellationToken = default)
    {
        var response = await ManagementClient.GetAsync(new Uri($"api/queues/%2F/{Uri.EscapeDataString(queue)}", UriKind.Relative), cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken))!;
    }

    public async Task PutPolicyAsync(string name, string pattern, int priority, JsonObject definition, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["pattern"] = pattern,
            ["priority"] = priority,
            ["apply-to"] = "quorum_queues",
            ["definition"] = definition,
        };
        var response = await ManagementClient.PutAsJsonAsync(new Uri($"api/policies/%2F/{Uri.EscapeDataString(name)}", UriKind.Relative), body, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeletePolicyAsync(string name, CancellationToken cancellationToken = default)
    {
        var response = await ManagementClient.DeleteAsync(new Uri($"api/policies/%2F/{Uri.EscapeDataString(name)}", UriKind.Relative), cancellationToken);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    private HttpClient ManagementClient => _managementClient ?? throw new InvalidOperationException("O broker ainda não foi iniciado.");

    private async Task ExecAsync(CancellationToken cancellationToken, params string[] command)
    {
        var result = await _container.ExecAsync(command, cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{string.Join(' ', command)}' falhou com código {result.ExitCode}: {result.Stderr} {result.Stdout}");
        }
    }
}
