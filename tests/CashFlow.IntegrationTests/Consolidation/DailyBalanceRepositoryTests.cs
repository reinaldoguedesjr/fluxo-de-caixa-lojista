using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Balances;
using CashFlow.Consolidation.Domain.Entries;
using CashFlow.Consolidation.Infrastructure.Persistence;
using CashFlow.TestSupport.Postgres;
using Dapper;

namespace CashFlow.IntegrationTests.Consolidation;

/// <summary>
/// Inbox + UPSERT contra PostgreSQL real: efeito único por mensagem e por lançamento, inclusive sob concorrência
/// (CA-10, CA-13 em escala reduzida), e a consulta de período com o acumulado anterior.
/// </summary>
public sealed class DailyBalanceRepositoryTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 12);

    private IsolationScope _scope = null!;
    private DailyBalanceRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _scope = await IsolationScope.CreateAsync(postgres.Server, TestContext.Current.CancellationToken);
        _repository = new DailyBalanceRepository(_scope.ConsolidationDataSource, TimeProvider.System);
    }

    public async ValueTask DisposeAsync() => await _scope.DisposeAsync();

    [Fact]
    public async Task O_sql_do_upsert_concorda_com_a_regra_do_dominio()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var entries = new[]
        {
            BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 1000m, Day),
            BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 300m, Day),
            BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 0.01m, Day),
        };
        var expected = DailyBalance.Empty(Day);
        foreach (var entry in entries)
        {
            (await _repository.ApplyOnceAsync(Guid.CreateVersion7(), entry, cancellationToken)).Should().Be(ConsolidationOutcome.Applied);
            expected = expected.Apply(entry, DateTimeOffset.UtcNow);
        }

        var period = await _repository.GetPeriodAsync(Day, Day, cancellationToken);

        var stored = period.Days.Should().ContainSingle().Subject;
        stored.Should().BeEquivalentTo(expected, options => options.Excluding(balance => balance.ConsolidatedAt));
        stored.NetAmount.Should().Be(699.99m);
        stored.ConsolidatedAt.Should().NotBeNull().And.BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        period.OpeningBalance.Should().Be(0m);
    }

    [Fact]
    public async Task Mesma_mensagem_e_mesmo_lancamento_contam_uma_vez_so()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var messageId = Guid.CreateVersion7();
        var entry = BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 100m, Day);

        var first = await _repository.ApplyOnceAsync(messageId, entry, cancellationToken);
        var sameMessage = await _repository.ApplyOnceAsync(messageId, entry, cancellationToken);
        var republished = await _repository.ApplyOnceAsync(Guid.CreateVersion7(), entry, cancellationToken);

        first.Should().Be(ConsolidationOutcome.Applied);
        sameMessage.Should().Be(ConsolidationOutcome.AlreadyProcessed, "entrega repetida pelo broker");
        republished.Should().Be(ConsolidationOutcome.AlreadyProcessed, "republicação pela Outbox com outro message_id");

        var balance = (await _repository.GetPeriodAsync(Day, Day, cancellationToken)).Days.Single();
        balance.TotalCredits.Should().Be(100m);
        balance.EntriesCount.Should().Be(1);
        (await CountProcessedAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Mesma_mensagem_em_oito_transacoes_simultaneas_e_aplicada_exatamente_uma_vez()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var messageId = Guid.CreateVersion7();
        var entry = BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 10m, Day);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => _repository.ApplyOnceAsync(messageId, entry, cancellationToken), cancellationToken)));

        outcomes.Count(outcome => outcome == ConsolidationOutcome.Applied).Should().Be(1);
        (await _repository.GetPeriodAsync(Day, Day, cancellationToken)).Days.Single().TotalCredits.Should().Be(10m);
    }

    [Fact]
    public async Task Quatro_consumidores_concorrentes_no_mesmo_dia_produzem_somas_exatas()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const int workers = 4;
        const int perWorker = 50;

        await Task.WhenAll(Enumerable.Range(0, workers).Select(worker => Task.Run(async () =>
        {
            var repository = new DailyBalanceRepository(_scope.ConsolidationDataSource, TimeProvider.System);
            for (var i = 0; i < perWorker; i++)
            {
                var type = i % 2 == 0 ? EntryType.Credit : EntryType.Debit;
                var entry = BalanceEntry.Create(Guid.CreateVersion7(), type, 1.25m, Day);
                (await repository.ApplyOnceAsync(Guid.CreateVersion7(), entry, cancellationToken)).Should().Be(ConsolidationOutcome.Applied);
            }
        }, cancellationToken)));

        var balance = (await _repository.GetPeriodAsync(Day, Day, cancellationToken)).Days.Single();
        balance.EntriesCount.Should().Be(workers * perWorker);
        balance.TotalCredits.Should().Be(workers * perWorker / 2 * 1.25m);
        balance.TotalDebits.Should().Be(workers * perWorker / 2 * 1.25m);
        (await CountProcessedAsync()).Should().Be(workers * perWorker);
    }

    [Fact]
    public async Task Periodo_devolve_so_os_dias_com_lancamentos_e_o_acumulado_anterior()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 500m, Day.AddDays(-5)), cancellationToken);
        await _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Debit, 120m, Day.AddDays(-1)), cancellationToken);
        await _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 30m, Day), cancellationToken);
        await _repository.ApplyOnceAsync(Guid.CreateVersion7(), BalanceEntry.Create(Guid.CreateVersion7(), EntryType.Credit, 1m, Day.AddDays(3)), cancellationToken);

        var period = await _repository.GetPeriodAsync(Day.AddDays(-1), Day.AddDays(2), cancellationToken);

        period.OpeningBalance.Should().Be(500m);
        period.Days.Select(day => day.Date).Should().ContainInOrder(Day.AddDays(-1), Day).And.HaveCount(2);
        period.Days[0].NetAmount.Should().Be(-120m);
        period.Days[1].NetAmount.Should().Be(30m);
    }

    private async Task<long> CountProcessedAsync()
    {
        await using var connection = await _scope.ConsolidationDataSource.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM consolidation.processed_messages");
    }
}
