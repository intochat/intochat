using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine;

namespace DigitalBrain.Tests;

public sealed class ArchitectureFacts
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

    [Fact]
    public void DigitalBrainCoreHasZeroForbiddenAssemblyReferences()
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
    public void SignalIsEmptyAbstractRecordAndNeuronTargetIsValueType()
    {
        Assert.True(typeof(Signal).IsAbstract);
        Assert.Empty(typeof(Signal).GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance));
        Assert.True(typeof(NeuronTarget).IsValueType);
    }

    [Fact]
    public void DigitalBrainEngineHasFlatPublicNamespaceZeroInternalsVisibleToAndJsonContext()
    {
        var assembly = typeof(Brain).Assembly;
        var exportedTypes = assembly.GetExportedTypes();
        Assert.NotEmpty(exportedTypes);
        Assert.All(exportedTypes, static t => Assert.Equal("DigitalBrain.Engine", t.Namespace));
        Assert.Empty(assembly.GetCustomAttributes<InternalsVisibleToAttribute>());
        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(WeightedSynapse)));
        Assert.NotNull(EngineJsonContext.Default.GetTypeInfo(typeof(WeightedSynapse[])));
    }

    [Fact]
    public void DigitalBrainAnalyzersHasNoGeneratorsAndNoInternalsVisibleTo()
    {
        var assemblyPath = typeof(DigitalBrain.Analyzers.TurnContinuationAnalyzer).Assembly.Location;
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();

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
}
