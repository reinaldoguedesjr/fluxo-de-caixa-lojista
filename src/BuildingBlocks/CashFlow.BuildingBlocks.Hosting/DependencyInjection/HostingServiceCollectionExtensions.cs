using CashFlow.BuildingBlocks.Hosting.Correlation;
using CashFlow.BuildingBlocks.Hosting.Errors;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CashFlow.BuildingBlocks.Hosting.DependencyInjection;

/// <summary>Registros comuns às APIs HTTP: correlação por requisição e tratamento de erros em ProblemDetails.</summary>
public static class HostingServiceCollectionExtensions
{
    /// <summary>
    /// Correlação, ProblemDetails e o handler genérico de exceções. Um contexto que traduza exceções de domínio
    /// registra o próprio <c>IExceptionHandler</c> antes de chamar aqui: os handlers rodam na ordem de registro.
    /// </summary>
    public static IServiceCollection AddCashFlowApiDefaults(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<CorrelationContext>();

        // Com ThrowOnBadRequest, corpo ilegível ou parâmetro inválido vira exceção e o ApiExceptionHandler responde
        // ProblemDetails com o campo, em vez de um 400 vazio.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();

        return services;
    }
}
