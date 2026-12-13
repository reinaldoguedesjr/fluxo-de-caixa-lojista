using System.Text.RegularExpressions;

namespace CashFlow.UnitTests.Architecture;

/// <summary>
/// Verifica a árvore de código-fonte: um tipo por arquivo, arquivo com o nome do tipo e namespace espelhando
/// a pasta. <c>Program.cs</c> fica de fora porque usa instruções de nível superior.
/// </summary>
public sealed partial class SourceFileConventionTests
{
    private static readonly string SourceRoot = Path.Combine(FindRepositoryRoot(), "src");

    [Fact]
    public void Cada_arquivo_declara_um_unico_tipo_com_o_nome_do_arquivo()
    {
        var files = SourceFiles().ToList();
        files.Should().NotBeEmpty();

        var violations = new List<string>();
        foreach (var file in files)
        {
            var declared = TopLevelTypeRegex().Matches(File.ReadAllText(file))
                .Select(match => match.Groups["name"].Value)
                .ToList();
            if (declared.Count != 1 || declared[0] != Path.GetFileNameWithoutExtension(file))
            {
                violations.Add($"{Path.GetRelativePath(SourceRoot, file)}: [{string.Join(", ", declared)}]");
            }
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void Cada_namespace_espelha_a_pasta_do_arquivo()
    {
        var files = SourceFiles().ToList();
        files.Should().NotBeEmpty();

        var violations = new List<string>();
        foreach (var file in files)
        {
            var project = FindProjectDirectory(file);
            var relativeFolder = Path.GetRelativePath(project, Path.GetDirectoryName(file)!);
            var expected = relativeFolder == "."
                ? Path.GetFileName(project)
                : $"{Path.GetFileName(project)}.{relativeFolder.Replace(Path.DirectorySeparatorChar, '.')}";
            var actual = NamespaceRegex().Match(File.ReadAllText(file)).Groups["name"].Value;
            if (actual != expected)
            {
                violations.Add($"{Path.GetRelativePath(SourceRoot, file)}: {actual} (esperado {expected})");
            }
        }

        violations.Should().BeEmpty();
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(SourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) != "Program.cs")
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    private static string FindProjectDirectory(string file)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(file)!);
        while (directory.GetFiles("*.csproj").Length == 0)
        {
            directory = directory.Parent!;
        }

        return directory.FullName;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CashFlow.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("CashFlow.slnx não encontrado acima da pasta de saída dos testes.");
    }

    // Declarações de nível superior começam na coluna 0 sob namespaces com escopo de arquivo; tipos aninhados são indentados.
    [GeneratedRegex(
        @"^(?:(?:public|internal|static|sealed|abstract|partial|readonly)\s+)*(?:class|record|interface|enum|struct)\s+(?<name>\w+)",
        RegexOptions.Multiline)]
    private static partial Regex TopLevelTypeRegex();

    [GeneratedRegex(@"^namespace\s+(?<name>[\w.]+);", RegexOptions.Multiline)]
    private static partial Regex NamespaceRegex();
}
