using System.Diagnostics;
using OpenTelemetry;

namespace CashFlow.BuildingBlocks.Hosting.Observability;

/// <summary>
/// Descarta os spans do Npgsql que não têm pai. O relay da Outbox, os health checks e o amostrador do backlog executam
/// SQL fora de qualquer requisição ou mensagem, a cada poucos segundos; cada comando virava um trace de um span só e,
/// em minutos, esses traces soltos eram dezenas de vezes mais numerosos que os de negócio. O SQL dentro de uma
/// requisição HTTP ou do processamento de uma mensagem tem pai e continua sendo exportado. Limpar a flag
/// <c>Recorded</c> faz os exportadores pularem o span.
/// </summary>
public sealed class RootDatabaseSpanFilter : BaseProcessor<Activity>
{
    public const string NpgsqlSourceName = "Npgsql";

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (data.Source.Name == NpgsqlSourceName && data.ParentId is null)
        {
            data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        }
    }
}
