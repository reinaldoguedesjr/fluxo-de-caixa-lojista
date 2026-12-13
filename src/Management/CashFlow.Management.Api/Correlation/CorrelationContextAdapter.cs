using CashFlow.BuildingBlocks.Hosting.Correlation;
using CashFlow.Management.Application.Abstractions;

namespace CashFlow.Management.Api.Correlation;

/// <summary>Expõe o <see cref="CorrelationContext"/> da requisição à aplicação pela porta <see cref="ICorrelationContext"/>.</summary>
internal sealed class CorrelationContextAdapter(CorrelationContext context) : ICorrelationContext
{
    public string? CorrelationId => context.CorrelationId;
}
