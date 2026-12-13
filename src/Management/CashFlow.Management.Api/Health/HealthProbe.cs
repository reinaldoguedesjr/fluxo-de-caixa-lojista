namespace CashFlow.Management.Api.Health;

/// <summary>
/// Sonda usada pelo HEALTHCHECK do Docker: o mesmo binário, chamado com <c>--health-probe</c>, consulta
/// <c>/health/ready</c> da instância local e sai com 0 ou 1. Evita instalar <c>curl</c> na imagem de runtime.
/// </summary>
internal static class HealthProbe
{
    public const string Argument = "--health-probe";

    public static bool IsRequested(string[] args) => args.Contains(Argument, StringComparer.Ordinal);

    public static async Task<int> RunAsync()
    {
        var port = ResolvePort();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var response = await client.GetAsync(new Uri($"http://localhost:{port}/health/ready"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }

    // ASPNETCORE_HTTP_PORTS é o que a imagem oficial do .NET define (8080); fora do container, a porta do launchSettings.
    private static string ResolvePort()
    {
        var configured = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        return string.IsNullOrWhiteSpace(configured) ? "5100" : configured.Split(';', StringSplitOptions.RemoveEmptyEntries)[0];
    }
}
