namespace CashFlow.BuildingBlocks.Hosting.Correlation;

/// <summary>
/// Identificador de correlação da requisição corrente, uma instância por requisição. O middleware define o valor;
/// cada contexto o expõe à sua camada de aplicação pela porta que lhe convier, sem que a aplicação conheça HTTP.
/// </summary>
public sealed class CorrelationContext
{
    public string? CorrelationId { get; set; }
}
