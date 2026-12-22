using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine.Serialization;
using DigitalBrain.Engine.Synapses;
using Xunit;

namespace DigitalBrain.Architecture.Tests.Unit;

public sealed class FrameworkArchitectureFacts
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "IntoChat.",
        "Microsoft.Orleans.",
        "Microsoft.AspNetCore.",
        "Microsoft.Extensions.",
    ];

    private static readonly string[] ForbiddenCoreLeaks =
    [
        "WaveOptions",
        "Threshold",
        "NeuronTurn",
        "SynapseContext",
        "SynapseEffect",
    ];

    [Fact]
    public void DigitalBrainHasZeroForbiddenAssemblyReferences()
    {
        var referenced = typeof(IBrain).Assembly.GetReferencedAssemblies();
        var violations = referenced
            .Select(static a => a.Name ?? string.Empty)
            .Where(static name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || string.Equals(name, "System.Numerics.Tensors", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "DigitalBrain.Engine", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DigitalBrainCoreHasExactlyFivePureFilesWithZeroEngineLeaks()
    {
        var coreDir = LocateFrameworkSrcDirectory("DigitalBrain");
        var csFiles = GetSourceFiles(coreDir);
        Assert.Equal(5, csFiles.Length);

        foreach (var file in csFiles)
        {
            var lines = File.ReadAllLines(file);
            Assert.True(lines.Length <= 240, $"{Path.GetFileName(file)} has {lines.Length} lines (max 240).");
            Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
            var text = string.Join('\n', lines);
            foreach (var leak in ForbiddenCoreLeaks)
            {
                Assert.DoesNotContain(leak, text, StringComparison.Ordinal);
            }
        }

        var extensionTypes = typeof(IBrain).Assembly.GetExportedTypes()
            .Where(static t => t.Name.EndsWith("Extensions", StringComparison.Ordinal))
            .ToArray();
        Assert.Empty(extensionTypes);
    }

    [Fact]
    public void SignalIsAnEmptyAbstractRecordAndNeuronTargetIsValueType()
    {
        Assert.True(typeof(Signal).IsAbstract);
        var declaredProps = typeof(Signal).GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance);
        Assert.Empty(declaredProps);

        var customMethods = typeof(Signal)
            .GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance)
            .Where(static m => !m.IsSpecialName && m.GetCustomAttribute<CompilerGeneratedAttribute>() is null)
            .Where(static m => m.Name is not ("Equals" or "GetHashCode" or "ToString" or "<Clone>$"))
            .ToArray();
        Assert.Empty(customMethods);
        Assert.True(typeof(NeuronTarget).IsValueType);
    }

    [Fact]
    public void DigitalBrainEngineFilesObeyHygieneAndRegisterSynapsesInJsonContext()
    {
        foreach (var projectName in new[] { "DigitalBrain.Engine", "DigitalBrain.Runtime.Orleans", "DigitalBrain.Testing" })
        {
            var dir = LocateFrameworkSrcDirectory(projectName);
            var csFiles = GetSourceFiles(dir);
            Assert.NotEmpty(csFiles);
            foreach (var file in csFiles)
            {
                var lines = File.ReadAllLines(file);
                Assert.True(lines.Length <= 240, $"{projectName}/{Path.GetFileName(file)} has {lines.Length} lines (max 240).");
                Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
            }
        }

        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(WeightedSynapse)));
        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(WeightedSynapse[])));
        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(VennSynapse)));
        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(VennSynapse[])));
    }

    private static string[] GetSourceFiles(string dir)
        => [.. Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))];

    private static string LocateFrameworkSrcDirectory(string projectName)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "framework", "src", projectName);
            if (Directory.Exists(candidate)) { return candidate; }
            current = current.Parent;
        }

        throw new DirectoryNotFoundException($"Could not locate framework/src/{projectName} from test base directory.");
    }
}
