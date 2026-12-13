namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Parâmetros do consumidor de eventos (proposta de mensageria, D2 e D4).</summary>
public sealed class ConsumerOptions
{
    public const string SectionName = "Consumer";

    /// <summary>Entregas não confirmadas que o broker mantém em voo por consumidor. 16 cobre o dispatcher sem alongar a cauda de reentrega em queda.</summary>
    public ushort Prefetch { get; set; } = 16;

    /// <summary>Handlers executando em paralelo por réplica. O UPSERT é o gargalo; 4 é o ponto de partida do benchmark.</summary>
    public ushort DispatchConcurrency { get; set; } = 4;

    /// <summary>Esperas entre tentativas em processo para falha transitória. Esgotadas, a falha vira infraestrutura indisponível.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; set; } = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>Tempo máximo do <c>SELECT 1</c> que decide se o consumo pode voltar.</summary>
    public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Primeira espera em pausa; dobra a cada probe que falha até <see cref="PauseMaxDelay"/>.</summary>
    public TimeSpan PauseInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan PauseMaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Meia-abertura: o backoff só zera após estas mensagens seguidas com sucesso ou após <see cref="HalfOpenStableWindow"/> consumindo.</summary>
    public int HalfOpenSuccesses { get; set; } = 5;

    public TimeSpan HalfOpenStableWindow { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Quanto o desligamento espera os handlers em voo terminarem antes de cancelá-los.</summary>
    public TimeSpan ShutdownDrainTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public bool IsValid() =>
        Prefetch > 0
        && DispatchConcurrency > 0
        && Prefetch >= DispatchConcurrency
        && RetryDelays.All(delay => delay >= TimeSpan.Zero)
        && ProbeTimeout > TimeSpan.Zero
        && PauseInitialDelay > TimeSpan.Zero
        && PauseMaxDelay >= PauseInitialDelay
        && HalfOpenSuccesses > 0
        && HalfOpenStableWindow > TimeSpan.Zero
        && ShutdownDrainTimeout > TimeSpan.Zero;
}
