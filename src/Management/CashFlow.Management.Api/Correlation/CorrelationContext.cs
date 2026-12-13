using CashFlow.Management.Application.Abstractions;

namespace CashFlow.Management.Api.Correlation;

/// <summary>Instância por requisição; o middleware define o valor e a aplicação o lê pela porta <see cref="ICorrelationContext"/>.</summary>
internal sealed class CorrelationContext : ICorrelationContext
{
    public string? CorrelationId { get; set; }
}
