namespace CashFlow.Consolidation.Application.Consolidation;

/// <summary>Desfecho de consolidar um evento. Nos dois casos o consumidor confirma a mensagem: o efeito está garantido.</summary>
public enum ConsolidationOutcome
{
    /// <summary>O lançamento foi somado ao saldo do dia.</summary>
    Applied,

    /// <summary>A mensagem (ou o lançamento) já tinha sido aplicada; o saldo não foi tocado.</summary>
    AlreadyProcessed,
}
