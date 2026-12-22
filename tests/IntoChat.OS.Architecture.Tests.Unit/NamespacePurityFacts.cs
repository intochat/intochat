using System.Text.RegularExpressions;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed partial class NamespacePurityFacts
{
    private const string SolutionFile = "Intochat.OS.slnx";

    private static readonly string[] EvictedDumpDirectories =
    [
        Path.Combine("src", "IntoChat.OS.Contracts", "Foundation"),
        Path.Combine("src", "IntoChat.OS.UI", "Core"),
        Path.Combine("src", "IntoChat.OS.Host", "IdentityLocal"),
        Path.Combine("src", "IntoChat.OS.Host", "RuntimeHttp"),
    ];

    [GeneratedRegex(@"^\s*namespace\s+DigitalBrain(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DigitalBrainNamespaceDeclarationRegex();

    [Fact]
    public void NoSourceOrTestFileOutsideFrameworkDeclaresDigitalBrainNamespace()
    {
        var root = FindRepoRoot();
        var violations = new[] { "src", "tests" }
            .SelectMany(folder => FindDigitalBrainNamespaceDeclarations(root, Path.Combine(root, folder)))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Files outside framework/ declaring a DigitalBrain namespace:\n" + string.Join('\n', violations));
    }

    private static IEnumerable<string> FindDigitalBrainNamespaceDeclarations(string root, string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(folderPath, "*.cs", SearchOption.AllDirectories))
        {
            if (!IsBuildArtifact(file) && DigitalBrainNamespaceDeclarationRegex().IsMatch(File.ReadAllText(file)))
            {
                yield return Path.GetRelativePath(root, file);
            }
        }
    }

    [Fact]
    public void NoOsProductionAssemblyDefinesTypesInDigitalBrainNamespace()
    {
        var violations = new List<string>();

        foreach (var type in ProductionArchitecture.Types)
        {
            var assemblyName = type.Assembly.GetName().Name;
            if (assemblyName is not null && assemblyName.StartsWith("DigitalBrain", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(type.Namespace, "DigitalBrain", StringComparison.Ordinal)
                || type.Namespace?.StartsWith("DigitalBrain.", StringComparison.Ordinal) == true)
            {
                violations.Add($"{assemblyName}: {type.FullName}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "OS production assemblies defining types in a DigitalBrain namespace:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void NoEvictedFrameworkDumpDirectoriesExistInContractsUiOrHost()
    {
        var root = FindRepoRoot();
        var existing = EvictedDumpDirectories
            .Where(relative => Directory.Exists(Path.Combine(root, relative)))
            .ToList();

        Assert.True(
            existing.Count == 0,
            "Evicted framework dump directories still exist:\n" + string.Join('\n', existing));
    }

    private static bool IsBuildArtifact(string path)
        => path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part is "bin" or "obj" or "artifacts");

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFile)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFile} not found above {AppContext.BaseDirectory}.");
    }
}
