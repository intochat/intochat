using System.Reflection;
using System.Text.RegularExpressions;
using IntoChat.Modules;
using IntoChat.Neurons;

namespace IntoChat.Architecture.Tests.Unit;

public sealed partial class NamespacePurityFacts
{
    private const string SolutionFile = "IntoChat.slnx";

    private static readonly string[] EvictedDumpDirectories =
    [
        Path.Combine("src", "IntoChat.Contracts", "Foundation"),
        Path.Combine("src", "IntoChat.UI", "Core"),
        Path.Combine("src", "IntoChat.Host", "IdentityLocal"),
        Path.Combine("src", "IntoChat.Host", "RuntimeHttp"),
        Path.Combine("src", "Features"),
        Path.Combine("src", "Contexts"),
        Path.Combine("src", "Components"),
    ];

    [GeneratedRegex(@"^\s*namespace\s+DigitalBrain(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DigitalBrainNamespaceDeclarationRegex();

    [GeneratedRegex(@"^\s*namespace\s+IntoChat\.OS(\b|\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LegacyIntoChatOsNamespaceDeclarationRegex();

    [Fact]
    public void NoSourceOrTestFileOutsideFrameworkDeclaresDigitalBrainOrLegacyIntoChatOsNamespace()
    {
        var root = FindRepoRoot();
        var violations = new[] { "src", "tests" }
            .SelectMany(folder => FindForbiddenNamespaceDeclarations(root, Path.Combine(root, folder)))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Files outside framework/ declaring a forbidden DigitalBrain or IntoChat.OS namespace:\n" + string.Join('\n', violations));
    }

    private static IEnumerable<string> FindForbiddenNamespaceDeclarations(string root, string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(folderPath, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildArtifact(file))
            {
                continue;
            }

            var content = File.ReadAllText(file);
            if (DigitalBrainNamespaceDeclarationRegex().IsMatch(content)
                || LegacyIntoChatOsNamespaceDeclarationRegex().IsMatch(content))
            {
                yield return Path.GetRelativePath(root, file);
            }
        }
    }

    [Fact]
    public void NoProductionAssemblyDefinesTypesInDigitalBrainOrLegacyIntoChatOsNamespace()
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
                || type.Namespace?.StartsWith("DigitalBrain.", StringComparison.Ordinal) == true
                || string.Equals(type.Namespace, "IntoChat.OS", StringComparison.Ordinal)
                || type.Namespace?.StartsWith("IntoChat.OS.", StringComparison.Ordinal) == true)
            {
                violations.Add($"{assemblyName}: {type.FullName}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Production assemblies defining types in a DigitalBrain or IntoChat.OS namespace:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void ContractsAssemblyContainsZeroNeuronImplementations()
    {
        var contractsAssembly = typeof(IntoChat.Brains.IBrain).Assembly;
        var neuronTypes = contractsAssembly.GetTypes()
            .Where(static t => t is { IsClass: true, IsAbstract: false } && t.IsDefined(typeof(NeuronAttribute), inherit: false))
            .Select(static t => t.FullName ?? t.Name)
            .ToList();

        Assert.True(
            neuronTypes.Count == 0,
            "IntoChat.Contracts must remain pure and declare 0 [Neuron] implementations:\n" + string.Join('\n', neuronTypes));
    }

    [Fact]
    public void EveryModuleAssemblyDeclaresAtMostOneIModule()
    {
        var violations = new List<string>();
        var moduleAssemblies = ProductionArchitecture.Types
            .Select(static t => t.Assembly)
            .Distinct()
            .Where(static asm => asm.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Any(static m => m.Key is "IntoChat.Module" or "IntoChat.OS.Module" && m.Value == "true"));

        foreach (var asm in moduleAssemblies)
        {
            var modules = asm.GetTypes()
                .Where(static t => t is { IsClass: true, IsAbstract: false } && typeof(IModule).IsAssignableFrom(t) && t.IsDefined(typeof(ModuleAttribute), inherit: false))
                .Select(static t => t.FullName ?? t.Name)
                .ToList();
            if (modules.Count > 1)
            {
                violations.Add($"{asm.GetName().Name}: {string.Join(", ", modules)}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Module assemblies declaring more than one [Module] IModule:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void NoEvictedFrameworkOrLegacyModuleDirectoriesExist()
    {
        var root = FindRepoRoot();
        var existing = EvictedDumpDirectories
            .Where(relative => Directory.Exists(Path.Combine(root, relative)))
            .ToList();

        Assert.True(
            existing.Count == 0,
            "Evicted or retired directories still exist:\n" + string.Join('\n', existing));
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
