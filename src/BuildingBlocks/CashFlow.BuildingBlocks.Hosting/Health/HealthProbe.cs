namespace CashFlow.BuildingBlocks.Hosting.Health;

/// <summary>
/// Sonda usada pelo HEALTHCHECK do Docker: o mesmo binário, chamado com <c>--health-probe</c>, consulta
/// <c>/health/ready</c> da instância local e sai com 0 ou 1. Evita instalar <c>curl</c> na imagem de runtime.
/// </summary>
public static class HealthProbe
{
    public const string Argument = "--health-probe";

    public static bool IsRequested(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Contains(Argument, StringComparer.Ordinal);
    }

    /// <param name="defaultPort">Porta usada fora do container, quando <c>ASPNETCORE_HTTP_PORTS</c> não está definida.</param>
    public static async Task<int> RunAsync(int defaultPort)
    {
        var port = ResolvePort(defaultPort);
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
    private static string ResolvePort(int defaultPort)
    {
        var configured = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        return string.IsNullOrWhiteSpace(configured)
            ? defaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : configured.Split(';', StringSplitOptions.RemoveEmptyEntries)[0];
    }
}
