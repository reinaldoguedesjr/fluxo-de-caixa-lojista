using CashFlow.Management.Infrastructure.Outbox;
using CashFlow.TestSupport.Postgres;
using Dapper;

namespace CashFlow.IntegrationTests.Messaging;

/// <summary>Claim com lease e <c>SKIP LOCKED</c> contra PostgreSQL real: a base da coordenação entre réplicas.</summary>
public sealed class OutboxStoreTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private IsolationScope _scope = null!;
    private OutboxStore _store = null!;

    public async ValueTask InitializeAsync()
    {
        _scope = await IsolationScope.CreateAsync(postgres.Server, TestContext.Current.CancellationToken);
        _store = new OutboxStore(_scope.ManagementDataSource);
    }

    public async ValueTask DisposeAsync() => await _scope.DisposeAsync();

    [Fact]
    public async Task Claim_devolve_em_ordem_de_insercao_conta_a_tentativa_e_aplica_o_lease()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var ids = await OutboxSeed.InsertAsync(_scope, 3, cancellationToken);

        var claimed = await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken);

        claimed.Select(message => message.MessageId).Should().Equal(ids);
        claimed.Should().OnlyContain(message => message.Attempts == 1 && message.MessageType == "entry.recorded.v1" && message.Payload.Contains("\"eventId\"", StringComparison.Ordinal));
        claimed.Should().OnlyContain(message => message.OccurredAt.Offset == TimeSpan.Zero);

        var again = await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken);
        again.Should().BeEmpty("linhas com lease vigente não são reivindicadas de novo");
    }

    [Fact]
    public async Task Lease_expirado_volta_a_ser_elegivel_e_conta_outra_tentativa()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 1, cancellationToken);
        await _store.ClaimAsync(10, TimeSpan.FromMilliseconds(300), cancellationToken);

        await Task.Delay(400, cancellationToken);
        var reclaimed = await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken);

        reclaimed.Should().ContainSingle().Which.Attempts.Should().Be(2);
    }

    [Fact]
    public async Task Duas_reivindicacoes_concorrentes_dividem_as_linhas_sem_repetir()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 50, cancellationToken);

        var results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => _store.ClaimAsync(20, TimeSpan.FromSeconds(30), cancellationToken)));

        var all = results.SelectMany(batch => batch).ToList();
        all.Should().HaveCount(50);
        all.Select(message => message.Id).Should().OnlyHaveUniqueItems("SKIP LOCKED garante que réplicas simultâneas não peguem a mesma linha");
    }

    [Fact]
    public async Task Marcar_publicada_limpa_lease_e_erro_e_a_linha_sai_das_pendentes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 1, cancellationToken);
        var message = (await _store.ClaimAsync(1, TimeSpan.FromSeconds(30), cancellationToken)).Single();
        await _store.RecordFailureAsync(message.Id, "erro anterior", TimeSpan.Zero, cancellationToken);

        await _store.MarkPublishedAsync([message.Id], cancellationToken);

        var row = await ReadRowAsync(message.Id, cancellationToken);
        row.PublishedAt.Should().NotBeNull();
        row.LockedUntil.Should().BeNull();
        row.LastError.Should().BeNull();
        row.Attempts.Should().Be(1);
        (await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Registrar_falha_guarda_o_erro_truncado_e_agenda_a_proxima_tentativa()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 1, cancellationToken);
        var message = (await _store.ClaimAsync(1, TimeSpan.FromSeconds(30), cancellationToken)).Single();

        await _store.RecordFailureAsync(message.Id, new string('x', 5000), TimeSpan.FromMinutes(5), cancellationToken);

        var row = await ReadRowAsync(message.Id, cancellationToken);
        row.LastError.Should().HaveLength(OutboxStore.MaxErrorLength);
        row.PublishedAt.Should().BeNull();
        row.LockedUntil.Should().BeAfter(DateTime.UtcNow.AddMinutes(4));
        (await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken)).Should().BeEmpty("a linha só volta depois do agendamento");
    }

    [Fact]
    public async Task Liberar_devolve_as_linhas_e_a_tentativa_contada_no_claim()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OutboxSeed.InsertAsync(_scope, 3, cancellationToken);
        var claimed = await _store.ClaimAsync(3, TimeSpan.FromSeconds(30), cancellationToken);

        await _store.ReleaseAsync(claimed.Skip(1).Select(message => message.Id).ToList(), cancellationToken);

        var released = await _store.ClaimAsync(10, TimeSpan.FromSeconds(30), cancellationToken);
        released.Should().HaveCount(2);
        released.Should().OnlyContain(message => message.Attempts == 1, "a tentativa devolvida no release foi recontada neste claim");
        (await ReadRowAsync(claimed[0].Id, cancellationToken)).LockedUntil.Should().NotBeNull("a primeira não foi liberada");
    }

    private async Task<(DateTime? PublishedAt, DateTime? LockedUntil, string? LastError, int Attempts)> ReadRowAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await _scope.ManagementDataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<(DateTime?, DateTime?, string?, int)>(
            "SELECT published_at, locked_until, last_error, attempts FROM management.outbox_messages WHERE id = @Id",
            new { Id = id });
    }
}
