using System.Text.Json;
using FluentValidation.Results;

namespace CashFlow.Consolidation.Application.Common;

/// <summary>Converte falhas do FluentValidation para o formato da aplicação, com o nome do campo em camelCase.</summary>
public static class ValidationResultExtensions
{
    public static IReadOnlyList<ValidationError> ToValidationErrors(this ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Errors
            .Select(failure => new ValidationError(JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName), failure.ErrorMessage))
            .ToList();
    }
}
