using System.Text;
using System.Text.Json.Nodes;
using CashFlow.TestSupport.Postgres;
using CashFlow.TestSupport.RabbitMq;
using Dapper;

namespace CashFlow.IntegrationTests.Consolidation;

/// <summary>Leitura direta do banco de consolidação e dos health checks, para as asserções dos cenários do consumidor.</summary>
internal static class ConsolidationState
{
    public sealed record Day(DateOnly EntryDate, decimal TotalCredits, decimal TotalDebits, int EntriesCount)
    {
        public DateOnly Date => EntryDate;

        public decimal NetAmount => TotalCredits - TotalDebits;
    }

    public static async Task<IReadOnlyList<Day>> DaysAsync(IsolationScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await scope.ConsolidationDataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<Day>(new CommandDefinition(
            "SELECT entry_date AS EntryDate, total_credits AS TotalCredits, total_debits AS TotalDebits, entries_count AS EntriesCount FROM consolidation.daily_balances ORDER BY entry_date",
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public static async Task<Day?> DayAsync(IsolationScope scope, DateOnly date, CancellationToken cancellationToken) =>
        (await DaysAsync(scope, cancellationToken)).SingleOrDefault(day => day.Date == date);

    public static async Task<long> ProcessedMessagesAsync(IsolationScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await scope.ConsolidationDataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition("SELECT count(*) FROM consolidation.processed_messages", cancellationToken: cancellationToken));
    }

    public static async Task<JsonObject> HealthAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), cancellationToken);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!.AsObject();
    }

    public static JsonObject Check(JsonObject health, string name) =>
        health["checks"]!.AsArray().Single(check => check!["name"]!.GetValue<string>() == name)!.AsObject();

    public static string? Header(ReceivedMessage message, string key) =>
        message.Properties.Headers is { } headers && headers.TryGetValue(key, out var value)
            ? value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string text => text,
                _ => value?.ToString(),
            }
            : null;
}
