using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine;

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

    private static readonly string[] ForbiddenExactReferences =
    [
        "System.Numerics.Tensors",
        "System.Text.Json",
        "System.Security.Cryptography",
        "DigitalBrain.Engine",
    ];

    private static readonly string[] ExpectedCoreFiles =
    [
        "BrainId.cs",
        "CauseId.cs",
        "IBrain.cs",
        "Impulse.cs",
        "INeuron.cs",
        "ISynapse.cs",
        "NeuronId.cs",
        "NeuronTarget.cs",
        "Outcome.cs",
        "Signal.cs",
        "SynapseId.cs",
    ];

    private static readonly string[] ForbiddenCoreLeaks =
    [
        "WaveOptions",
        "Threshold",
        "NeuronTurn",
        "SynapseContext",
        "SynapseEffect",
        "NeuronBase",
        "ParsableStringJsonConverter",
    ];

    [Fact]
    public void DigitalBrainHasZeroForbiddenAssemblyReferences()
    {
        var referenced = typeof(IBrain).Assembly.GetReferencedAssemblies();
        var violations = referenced
            .Select(static a => a.Name ?? string.Empty)
            .Where(static name => ForbiddenPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || ForbiddenExactReferences.Any(f => string.Equals(name, f, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DigitalBrainCoreHasExactlyElevenPureSingleConceptFiles()
    {
        var coreDir = LocateFrameworkSrcDirectory("DigitalBrain");
        var csFiles = GetSourceFiles(coreDir);
        var actualNames = csFiles.Select(Path.GetFileName).OrderBy(static n => n, StringComparer.Ordinal).ToArray();
        var expectedNames = ExpectedCoreFiles.OrderBy(static n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedNames, actualNames);

        foreach (var file in csFiles)
        {
            AssertPureCoreFile(file);
        }

        var exportedTypes = typeof(IBrain).Assembly.GetExportedTypes();
        Assert.Equal(11, exportedTypes.Length);
        Assert.DoesNotContain(exportedTypes, static t => t.Name.EndsWith("Extensions", StringComparison.Ordinal));
        Assert.DoesNotContain(exportedTypes, static t => t.Name is "NeuronBase" or "SignalTypes" or "ParsableStringJsonConverter");
    }

    private static void AssertPureCoreFile(string file)
    {
        var lines = File.ReadAllLines(file);
        Assert.True(lines.Length <= 65, $"{Path.GetFileName(file)} has {lines.Length} lines (max 65).");
        Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
        var text = string.Join('\n', lines);
        foreach (var leak in ForbiddenCoreLeaks)
        {
            Assert.DoesNotContain(leak, text, StringComparison.Ordinal);
        }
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
    }

    private static readonly string[] ForbiddenEngineTypes =
    [
        "BrainState",
        "CsrSynapseField",
        "CsrEdge",
        "CausalMemory",
        "CauseTrace",
        "CausalHopActivation",
        "ResonanceEngine",
        "CausalStdpRule",
        "IBrainEngine",
        "CompositeBrainEngine",
        "HebbianPlasticityEngine",
        "HexagonalGridPlasticity",
        "JacobiSvdSolver",
    ];

    [Fact]
    public void DigitalBrainEngineHasFlatPublicNamespaceZeroLeakedInternalsAndZeroInternalsVisibleTo()
    {
        var assembly = typeof(Brain).Assembly;
        var exportedTypes = assembly.GetExportedTypes();
        Assert.NotEmpty(exportedTypes);
        Assert.All(exportedTypes, static t => Assert.Equal("DigitalBrain.Engine", t.Namespace));
        Assert.DoesNotContain(exportedTypes, static t =>
            t.Name.StartsWith("Procrustes", StringComparison.Ordinal)
            || t.Name.StartsWith("Venn", StringComparison.Ordinal)
            || ForbiddenEngineTypes.Contains(t.Name, StringComparer.Ordinal));
        Assert.Empty(assembly.GetCustomAttributes<InternalsVisibleToAttribute>());
    }

    [Fact]
    public void DigitalBrainAnalyzersHasStrictlyThreePureDomainFilesAndZeroGenerators()
    {
        var dir = LocateFrameworkSrcDirectory("DigitalBrain.Analyzers");
        var csFiles = GetSourceFiles(dir);
        var actualNames = csFiles.Select(Path.GetFileName).OrderBy(static n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["PillarPurityAnalyzer.cs", "Rules.cs", "TurnContinuationAnalyzer.cs"], actualNames);

        foreach (var file in csFiles)
        {
            var lines = File.ReadAllLines(file);
            Assert.True(lines.Length <= 80, $"{Path.GetFileName(file)} has {lines.Length} lines (max 80).");
            Assert.DoesNotContain(lines, static l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) || l.TrimStart().StartsWith("/*", StringComparison.Ordinal));
        }

        AssertAnalyzerAssemblyMetadata(LocateAnalyzerAssemblyPath());
    }

    private static void AssertAnalyzerAssemblyMetadata(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var exported = md.TypeDefinitions
            .Select(md.GetTypeDefinition)
            .Where(static t => (t.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public)
            .Select(t => md.GetString(t.Name))
            .OrderBy(static n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["PillarPurityAnalyzer", "TurnContinuationAnalyzer"], exported);
        Assert.DoesNotContain(md.TypeDefinitions.SelectMany(t => md.GetTypeDefinition(t).GetInterfaceImplementations()),
            h => GetTypeRefName(md, md.GetInterfaceImplementation(h).Interface) == "IIncrementalGenerator");
        Assert.DoesNotContain(md.GetAssemblyDefinition().GetCustomAttributes(),
            h => GetAttributeName(md, md.GetCustomAttribute(h)) == "InternalsVisibleToAttribute");
    }

    private static string GetTypeRefName(MetadataReader md, EntityHandle handle)
        => handle.Kind == HandleKind.TypeReference ? md.GetString(md.GetTypeReference((TypeReferenceHandle)handle).Name) : string.Empty;

    private static string GetAttributeName(MetadataReader md, CustomAttribute attr)
        => attr.Constructor.Kind == HandleKind.MemberReference
            ? GetTypeRefName(md, md.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent)
            : string.Empty;

    private static string LocateAnalyzerAssemblyPath()
    {
        var configDir = Path.GetFileName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var binRoot = Path.GetDirectoryName(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)))!;
        var candidate = Path.Combine(binRoot, "DigitalBrain.Analyzers", configDir, "DigitalBrain.Analyzers.dll");
        return File.Exists(candidate) ? candidate : throw new FileNotFoundException("Could not locate DigitalBrain.Analyzers.dll.", candidate);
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
