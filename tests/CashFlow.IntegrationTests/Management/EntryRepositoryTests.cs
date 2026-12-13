using System.Text.Json;
using CashFlow.Management.Application.Abstractions;
using CashFlow.Management.Application.Contracts;
using CashFlow.Management.Domain.Entries;
using CashFlow.Management.Infrastructure.Diagnostics;
using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.Management.Infrastructure.Persistence;
using CashFlow.TestSupport.Postgres;
using Dapper;
using Npgsql;

namespace CashFlow.IntegrationTests.Management;

/// <summary>Repositório contra PostgreSQL real: atomicidade lançamento + Outbox, leitura e consulta paginada.</summary>
public sealed class EntryRepositoryTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private IsolationScope _scope = null!;
    private EntryRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _scope = await IsolationScope.CreateAsync(postgres.Server, TestContext.Current.CancellationToken);
        _repository = new EntryRepository(_scope.ManagementDataSource, new OutboxSignal(), new ManagementMetrics());
    }

    public async ValueTask DisposeAsync() => await _scope.DisposeAsync();

    [Fact]
    public async Task AddAsync_grava_lancamento_e_mensagem_da_outbox_juntos()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = Entry.Record(EntryType.Credit, 1234.56m, Today, "venda", Today, Now);
        var integrationEvent = ToEvent(entry);

        await _repository.AddAsync(entry, integrationEvent, "corr-abc", cancellationToken);

        var stored = await _repository.GetByIdAsync(entry.Id, cancellationToken);
        stored.Should().NotBeNull();
        stored!.Should().BeEquivalentTo(entry);

        await using var connection = await _scope.ManagementDataSource.OpenConnectionAsync(cancellationToken);
        var outbox = await connection.QuerySingleAsync<(Guid MessageId, string MessageType, string Payload, string? CorrelationId, DateTime? PublishedAt, int Attempts)>(
            "SELECT message_id, message_type, payload::text, correlation_id, published_at, attempts FROM management.outbox_messages");

        outbox.MessageId.Should().Be(integrationEvent.EventId);
        outbox.MessageType.Should().Be("entry.recorded.v1");
        outbox.CorrelationId.Should().Be("corr-abc");
        outbox.PublishedAt.Should().BeNull();
        outbox.Attempts.Should().Be(0);
        JsonSerializer.Deserialize<EntryRecordedV1>(outbox.Payload, EventSerializerOptions.Default).Should().Be(integrationEvent);
    }

    [Fact]
    public async Task AddAsync_desfaz_o_lancamento_se_a_outbox_falhar()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = Entry.Record(EntryType.Credit, 10m, Today, null, Today, Now);
        var firstEvent = ToEvent(first);
        await _repository.AddAsync(first, firstEvent, null, cancellationToken);

        // Reaproveitar o mesmo EventId viola o índice único da Outbox: o segundo lançamento não pode sobreviver sozinho.
        var second = Entry.Record(EntryType.Debit, 20m, Today, null, Today, Now);
        var duplicateEvent = ToEvent(second) with { EventId = firstEvent.EventId };

        var act = () => _repository.AddAsync(second, duplicateEvent, null, cancellationToken);

        await act.Should().ThrowAsync<PostgresException>().Where(exception => exception.SqlState == PostgresErrorCodes.UniqueViolation);
        (await _repository.GetByIdAsync(second.Id, cancellationToken)).Should().BeNull();

        await using var connection = await _scope.ManagementDataSource.OpenConnectionAsync(cancellationToken);
        (await connection.ExecuteScalarAsync<int>("SELECT count(*) FROM management.entries")).Should().Be(1);
        (await connection.ExecuteScalarAsync<int>("SELECT count(*) FROM management.outbox_messages")).Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_devolve_nulo_para_id_desconhecido()
    {
        (await _repository.GetByIdAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task SearchAsync_filtra_por_periodo_e_tipo_ordena_e_pagina()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeds = new (EntryType Type, decimal Amount, DateOnly Date)[]
        {
            (EntryType.Credit, 1m, new DateOnly(2026, 12, 3)),
            (EntryType.Debit, 2m, new DateOnly(2026, 12, 1)),
            (EntryType.Credit, 3m, new DateOnly(2026, 12, 2)),
            (EntryType.Credit, 4m, new DateOnly(2026, 12, 2)),
            (EntryType.Debit, 5m, new DateOnly(2026, 12, 5)),
        };
        foreach (var (type, amount, date) in seeds)
        {
            var entry = Entry.Record(type, amount, date, null, Today, Now);
            await _repository.AddAsync(entry, ToEvent(entry), null, cancellationToken);
        }

        var all = await _repository.SearchAsync(new EntrySearchCriteria(null, null, null, Page: 1, PageSize: 50), cancellationToken);
        all.TotalCount.Should().Be(5);
        all.Items.Select(entry => entry.Amount).Should().Equal(2m, 3m, 4m, 1m, 5m);

        var credits = await _repository.SearchAsync(new EntrySearchCriteria(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 3), EntryType.Credit, 1, 50), cancellationToken);
        credits.TotalCount.Should().Be(3);
        credits.Items.Select(entry => entry.Amount).Should().Equal(3m, 4m, 1m);

        var secondPage = await _repository.SearchAsync(new EntrySearchCriteria(null, null, null, Page: 2, PageSize: 2), cancellationToken);
        secondPage.TotalCount.Should().Be(5);
        secondPage.Items.Select(entry => entry.Amount).Should().Equal(4m, 1m);

        var beyond = await _repository.SearchAsync(new EntrySearchCriteria(null, null, null, Page: 9, PageSize: 2), cancellationToken);
        beyond.TotalCount.Should().Be(5, "o total não depende da página pedida");
        beyond.Items.Should().BeEmpty();
    }

    private static EntryRecordedV1 ToEvent(Entry entry) =>
        new(Guid.CreateVersion7(), entry.Id, entry.Type.ToString(), entry.Amount, entry.Date, entry.CreatedAt);
}
