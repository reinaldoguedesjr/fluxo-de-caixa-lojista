namespace CashFlow.TestSupport;

/// <summary>Localiza a raiz do repositório a partir da pasta de saída dos testes, para montar arquivos de <c>deploy/</c> nos containers.</summary>
public static class RepositoryRoot
{
    private static readonly Lazy<string> Resolved = new(Find);

    public static string Path => Resolved.Value;

    public static string Resolve(string relativePath) => System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relativePath));

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(System.IO.Path.Combine(directory.FullName, "CashFlow.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("CashFlow.slnx não encontrado acima da pasta de saída dos testes.");
    }
}
