namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Resumo da Outbox para asserções: publicadas, pendentes, com erro registrado e maior número de tentativas.</summary>
internal sealed record OutboxCounts(long Published, long Pending, long WithError, int MaxAttempts);
