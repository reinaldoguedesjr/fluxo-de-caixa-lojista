namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Parâmetros do relay (proposta §8.3). Os padrões servem para produção; os testes encurtam as pausas.</summary>
public sealed class OutboxRelayOptions
{
    public const string SectionName = "Outbox:Relay";

    /// <summary>Permite hospedar a API sem relay (por exemplo, réplicas só de leitura). Em testes sem broker fica desligado.</summary>
    public bool Enabled { get; set; } = true;

    public int BatchSize { get; set; } = 100;

    /// <summary>Quanto tempo uma linha reivindicada fica invisível para as outras réplicas. Maior que o timeout de publicação.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Intervalo de polling quando não chega sinal de commit.</summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Primeira pausa do relay após nack, bloqueio ou broker fora; dobra até <see cref="PauseMaxDelay"/>.</summary>
    public TimeSpan PauseInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan PauseMaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Teto do backoff por mensagem não roteável, que não pausa o relay.</summary>
    public TimeSpan UnroutableRetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    public bool IsValid() =>
        BatchSize > 0
        && LeaseDuration > TimeSpan.Zero
        && PollingInterval > TimeSpan.Zero
        && PauseInitialDelay > TimeSpan.Zero
        && PauseMaxDelay >= PauseInitialDelay
        && UnroutableRetryMaxDelay > TimeSpan.Zero;
}
