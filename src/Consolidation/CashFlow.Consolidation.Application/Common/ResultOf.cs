namespace CashFlow.Consolidation.Application.Common;

/// <summary>Fábricas de <see cref="Result{T}"/>. Fora do tipo genérico para que <c>Success</c> infira o tipo do valor.</summary>
public static class ResultOf
{
    public static Result<T> Success<T>(T value) => new(ResultStatus.Success, value, [], null);

    public static Result<T> Invalid<T>(IReadOnlyList<ValidationError> errors) => new(ResultStatus.Invalid, default, errors, null);

    public static Result<T> NotFound<T>(string message) => new(ResultStatus.NotFound, default, [], message);
}
