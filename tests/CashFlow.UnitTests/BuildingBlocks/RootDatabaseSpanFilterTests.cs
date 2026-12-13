using System.Diagnostics;
using CashFlow.BuildingBlocks.Hosting.Observability;

namespace CashFlow.UnitTests.BuildingBlocks;

public sealed class RootDatabaseSpanFilterTests : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly ActivitySource _npgsql = new(RootDatabaseSpanFilter.NpgsqlSourceName);
    private readonly ActivitySource _other = new("CashFlow.UnitTests.RootDatabaseSpanFilter");
    private readonly RootDatabaseSpanFilter _filter = new();

    public RootDatabaseSpanFilterTests()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source == _npgsql || source == _other,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    [Fact]
    public void Span_do_npgsql_sem_pai_deixa_de_ser_gravado()
    {
        using var activity = _npgsql.StartActivity("cashflow_management")!;
        activity.Stop();

        _filter.OnEnd(activity);

        activity.Recorded.Should().BeFalse();
    }

    [Fact]
    public void Span_do_npgsql_com_pai_continua_gravado()
    {
        using var parent = _other.StartActivity("POST /api/entries")!;
        using var child = _npgsql.StartActivity("cashflow_management")!;
        child.Stop();

        _filter.OnEnd(child);

        child.Recorded.Should().BeTrue();
    }

    [Fact]
    public void Span_do_npgsql_com_pai_remoto_continua_gravado()
    {
        var remote = new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, isRemote: true);
        using var activity = _npgsql.StartActivity("cashflow_consolidation", ActivityKind.Client, remote)!;
        activity.Stop();

        _filter.OnEnd(activity);

        activity.Recorded.Should().BeTrue();
    }

    [Fact]
    public void Span_raiz_de_outra_fonte_continua_gravado()
    {
        using var activity = _other.StartActivity("cashflow.events publish")!;
        activity.Stop();

        _filter.OnEnd(activity);

        activity.Recorded.Should().BeTrue();
    }

    public void Dispose()
    {
        _listener.Dispose();
        _npgsql.Dispose();
        _other.Dispose();
    }
}
