using System.Reflection;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Specifications;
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
            .Where(static name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DigitalBrainSourceFilesRespectLengthAndZeroCommentRules()
    {
        var coreDir = LocateFrameworkCoreDirectory();
        var csFiles = Directory.GetFiles(coreDir, "*.cs", SearchOption.AllDirectories)
            .Where(static p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(csFiles);
        foreach (var file in csFiles)
        {
            var lines = File.ReadAllLines(file);
            Assert.True(lines.Length <= 250, $"{Path.GetFileName(file)} has {lines.Length} lines (max 250).");
            Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EveryPublicKernelPolymorphicTypeIsRegisteredInDigitalBrainJsonContext()
    {
        var required = typeof(Brain).Assembly.GetExportedTypes()
            .Where(static t => t.IsClass && !t.IsAbstract && IsKernelPolymorphicType(t))
            .ToArray();

        Assert.NotEmpty(required);
        foreach (var type in required)
        {
            var typeInfo = DigitalBrainJsonContext.Default.GetTypeInfo(type);
            Assert.True(typeInfo is not null, $"{type.FullName} must be registered on DigitalBrainJsonContext.");
        }
    }

    private static bool IsKernelPolymorphicType(Type type)
        => typeof(Signal).IsAssignableFrom(type)
            || typeof(ISynapse).IsAssignableFrom(type)
            || typeof(INeuronSpecification).IsAssignableFrom(type)
            || typeof(ISignalSpecification).IsAssignableFrom(type);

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
