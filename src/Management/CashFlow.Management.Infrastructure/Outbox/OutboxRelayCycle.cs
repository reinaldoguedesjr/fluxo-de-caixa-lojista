namespace CashFlow.Management.Infrastructure.Outbox;

/// <summary>Resultado de uma passada do relay, com o que o laço de hospedagem precisa para decidir o próximo passo.</summary>
/// <param name="Claimed">Linhas reivindicadas nesta passada.</param>
/// <param name="Published">Confirmadas pelo broker e marcadas.</param>
/// <param name="Unroutable">Devolvidas pelo broker; reagendadas individualmente.</param>
/// <param name="PauseReason">Preenchido quando o lote foi interrompido por falha do broker; o relay deve pausar.</param>
/// <param name="Drain">Verdadeiro quando o lote veio cheio e sem falha de broker: há mais trabalho, não espere o polling.</param>
public sealed record OutboxRelayCycle(int Claimed, int Published, int Unroutable, PublishFailureKind? PauseReason, bool Drain)
{
    public static OutboxRelayCycle Idle { get; } = new(0, 0, 0, null, false);

    public bool Paused => PauseReason.HasValue;
}
