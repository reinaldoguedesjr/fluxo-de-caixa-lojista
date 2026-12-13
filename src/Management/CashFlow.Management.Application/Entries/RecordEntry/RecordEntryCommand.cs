namespace CashFlow.Management.Application.Entries.RecordEntry;

/// <summary>
/// Pedido de registro de lançamento como chega da borda. Os campos são opcionais e o tipo é texto de propósito: assim
/// a validação devolve "campo obrigatório" ou "tipo inválido" apontando o campo, em vez de um erro genérico de
/// desserialização.
/// </summary>
public sealed record RecordEntryCommand(string? Type, decimal? Amount, DateOnly? Date, string? Description);
