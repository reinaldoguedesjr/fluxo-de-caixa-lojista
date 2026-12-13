namespace CashFlow.Consolidation.Infrastructure.Messaging;

/// <summary>Decide se a dependência que derrubou o consumo voltou. Substituível em testes.</summary>
public interface IInfrastructureProbe
{
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken);
}
