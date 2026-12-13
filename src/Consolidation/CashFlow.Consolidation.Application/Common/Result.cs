namespace CashFlow.Consolidation.Application.Common;

/// <summary>
/// Resultado de um caso de uso: valor em caso de sucesso, ou a razão de não ter havido sucesso.
/// Instâncias são criadas por <see cref="ResultOf"/>, que mantém a inferência de tipo nos pontos de uso.
/// </summary>
public sealed class Result<T>
{
    private readonly T? _value;

    internal Result(ResultStatus status, T? value, IReadOnlyList<ValidationError> errors, string? message)
    {
        Status = status;
        _value = value;
        Errors = errors;
        Message = message;
    }

    public ResultStatus Status { get; }

    public bool IsSuccess => Status == ResultStatus.Success;

    /// <summary>Valor produzido. Só pode ser lido quando <see cref="IsSuccess"/> é verdadeiro.</summary>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException($"O resultado não tem valor: status {Status}.");

    /// <summary>Erros de validação; vazio fora do status <see cref="ResultStatus.Invalid"/>.</summary>
    public IReadOnlyList<ValidationError> Errors { get; }

    /// <summary>Mensagem para o status <see cref="ResultStatus.NotFound"/>.</summary>
    public string? Message { get; }
}
