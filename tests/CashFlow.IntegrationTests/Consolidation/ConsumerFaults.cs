using CashFlow.Consolidation.Application.Abstractions;
using CashFlow.Consolidation.Application.Consolidation;
using CashFlow.Consolidation.Domain.Entries;
using CashFlow.Consolidation.Infrastructure.Messaging;
using CashFlow.Consolidation.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace CashFlow.IntegrationTests.Consolidation;

/// <summary>
/// Injeção de falhas no Worker hospedado em processo: um decorador do repositório simula lentidão, falhas transitórias
/// e banco fora do ar de forma determinística, e um probe controlado decide quando a "infraestrutura" volta. O
/// consumidor real, o broker real e o banco real continuam no caminho; só a fronteira com o banco é manipulada.
/// </summary>
public sealed class ConsumerFaults
{
    private int _transientFailuresRemaining;
    private volatile bool _databaseDown;

    /// <summary>Enquanto verdadeiro, todo acesso ao repositório falha como conexão perdida e o probe responde que o banco está fora.</summary>
    public bool DatabaseDown
    {
        get => _databaseDown;
        set => _databaseDown = value;
    }

    /// <summary>Atraso artificial antes de cada acesso ao banco, para manter handlers em voo durante uma queda.</summary>
    public TimeSpan HandlerDelay { get; set; }

    /// <summary>Quantas chamadas seguintes ao repositório falham com <see cref="TimeoutException"/> (classificada como transitória).</summary>
    public int TransientFailuresRemaining
    {
        get => Volatile.Read(ref _transientFailuresRemaining);
        set => Volatile.Write(ref _transientFailuresRemaining, value);
    }

    public int RepositoryCalls { get; private set; }

    /// <summary>Substitui repositório e probe do Worker pelas versões controladas por esta instância.</summary>
    public void Install(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Scoped<IDailyBalanceRepository>(provider =>
            new FaultyRepository(new DailyBalanceRepository(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TimeProvider>()), this)));
        services.Replace(ServiceDescriptor.Singleton<IInfrastructureProbe>(provider =>
            new ControlledProbe(ActivatorUtilities.CreateInstance<PostgresProbe>(provider), this)));
    }

    private async Task BeforeDatabaseAccessAsync(CancellationToken cancellationToken)
    {
        RepositoryCalls++;
        if (HandlerDelay > TimeSpan.Zero)
        {
            await Task.Delay(HandlerDelay, cancellationToken);
        }

        if (DatabaseDown)
        {
            throw new NpgsqlException("Falha simulada ao ler do stream.", new IOException("Conexão com o banco encerrada pelo teste."));
        }

        if (Volatile.Read(ref _transientFailuresRemaining) > 0 && Interlocked.Decrement(ref _transientFailuresRemaining) >= 0)
        {
            throw new TimeoutException("Comando simulado excedeu o tempo limite.");
        }
    }

    private sealed class FaultyRepository(IDailyBalanceRepository inner, ConsumerFaults faults) : IDailyBalanceRepository
    {
        public async Task<ConsolidationOutcome> ApplyOnceAsync(Guid messageId, BalanceEntry entry, CancellationToken cancellationToken)
        {
            await faults.BeforeDatabaseAccessAsync(cancellationToken);
            return await inner.ApplyOnceAsync(messageId, entry, cancellationToken);
        }

        public Task<BalancePeriod> GetPeriodAsync(DateOnly firstDate, DateOnly lastDate, CancellationToken cancellationToken) =>
            inner.GetPeriodAsync(firstDate, lastDate, cancellationToken);
    }

    private sealed class ControlledProbe(IInfrastructureProbe inner, ConsumerFaults faults) : IInfrastructureProbe
    {
        public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) =>
            faults.DatabaseDown ? Task.FromResult(false) : inner.IsHealthyAsync(cancellationToken);
    }
}
