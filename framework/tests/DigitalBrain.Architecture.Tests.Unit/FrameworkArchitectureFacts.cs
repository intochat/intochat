using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Serialization;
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

    [Fact]
    public void DigitalBrainHasZeroForbiddenAssemblyReferences()
    {
        var referenced = typeof(Brain).Assembly.GetReferencedAssemblies();
        var violations = referenced
            .Select(static a => a.Name ?? string.Empty)
            .Where(static name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || string.Equals(name, "System.Numerics.Tensors", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DigitalBrainSourceFilesRespectLengthFileCountAndZeroCommentRules()
    {
        var coreDir = LocateFrameworkCoreDirectory();
        var csFiles = Directory.GetFiles(coreDir, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(csFiles);
        Assert.True(csFiles.Length <= 17, $"Expected <= 17 core .cs files, found {csFiles.Length}.");
        foreach (var file in csFiles)
        {
            var lines = File.ReadAllLines(file);
            Assert.True(lines.Length <= 240, $"{Path.GetFileName(file)} has {lines.Length} lines (max 240).");
            Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void SignalIsAnEmptyAbstractRecordAndEveryPublicSynapseIsRegisteredInJsonContext()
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

        var synapses = typeof(Brain).Assembly.GetExportedTypes()
            .Where(static t => t.IsClass && !t.IsAbstract && typeof(ISynapse).IsAssignableFrom(t))
            .ToArray();

        Assert.NotEmpty(synapses);
        foreach (var type in synapses)
        {
            Assert.NotNull(DigitalBrainJsonContext.Default.GetTypeInfo(type));
        }
    }

    [Fact]
    public void NeuronTargetIsValueType() => Assert.True(typeof(NeuronTarget).IsValueType);

    private static string LocateFrameworkCoreDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "framework", "src", "DigitalBrain");
            if (Directory.Exists(candidate)) { return candidate; }
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate framework/src/DigitalBrain from test base directory.");
    }
}
