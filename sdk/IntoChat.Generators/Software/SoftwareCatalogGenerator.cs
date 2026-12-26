using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Software;

[Generator(LanguageNames.CSharp)]
public sealed class SoftwareCatalogGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var localEntries = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { AttributeLists.Count: > 0 },
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        var composed = context.CompilationProvider.Select(static (compilation, ct) =>
        {
            var compose = compilation.Assembly.GetAttributes().Any(static a =>
                a.AttributeClass?.ToDisplayString() == "IntoChat.Software.ComposeSoftwareCatalogAttribute");
            if (!compose)
            {
                return (Compose: false, AssemblyName: compilation.AssemblyName ?? "Assembly", Referenced: ImmutableArray<SoftwarePackageEntry>.Empty);
            }

            var list = new List<SoftwarePackageEntry>();
            foreach (var referencedAssembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsCandidateAssembly(referencedAssembly.Name))
                {
                    continue;
                }

                CollectFromNamespace(referencedAssembly.GlobalNamespace, list, ct);
            }

            return (Compose: true, AssemblyName: compilation.AssemblyName ?? "Assembly", Referenced: list.ToImmutableArray());
        });

        context.RegisterSourceOutput(
            localEntries.Combine(composed),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right.Compose, pair.Right.AssemblyName, pair.Right.Referenced));
    }

    private static bool IsCandidateAssembly(string name)
        => name.StartsWith("IntoChat.", StringComparison.Ordinal)
            || name.Contains(".Software.", StringComparison.Ordinal)
            || name.StartsWith("Zaneris.", StringComparison.Ordinal)
            || name.StartsWith("ArtCraft.", StringComparison.Ordinal)
            || name.StartsWith("Hanzhad.", StringComparison.Ordinal);

    private static void CollectFromNamespace(INamespaceSymbol ns, List<SoftwarePackageEntry> list, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var type in ns.GetTypeMembers())
        {
            if (TryExtract(type) is { } entry)
            {
                list.Add(entry);
            }
        }

        foreach (var child in ns.GetNamespaceMembers())
        {
            CollectFromNamespace(child, list, ct);
        }
    }

    private static SoftwarePackageEntry? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        if (context.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol)
        {
            return null;
        }

        return TryExtract(symbol);
    }

    private static SoftwarePackageEntry? TryExtract(INamedTypeSymbol symbol)
    {
        if (symbol.IsAbstract || symbol.IsGenericType || symbol.DeclaredAccessibility != Accessibility.Public)
        {
            return null;
        }

        var attr = symbol.GetAttributes().FirstOrDefault(static a =>
            a.AttributeClass?.ToDisplayString() == "IntoChat.Software.SoftwarePackageAttribute");
        if (attr is null || attr.ConstructorArguments.Length < 3)
        {
            return null;
        }

        var implementsSoftware = symbol.AllInterfaces.Any(static i =>
            i.ToDisplayString() == "IntoChat.Software.ISoftware");
        if (!implementsSoftware)
        {
            return null;
        }

        var owner = attr.ConstructorArguments[0].Value as string ?? "";
        var name = attr.ConstructorArguments[1].Value as string ?? "";
        var version = attr.ConstructorArguments[2].Value as string ?? "";
        var fullType = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return new SoftwarePackageEntry(owner, name, version, fullType);
    }

    private static void Emit(
        SourceProductionContext context,
        ImmutableArray<SoftwarePackageEntry> localEntries,
        bool compose,
        string assemblyName,
        ImmutableArray<SoftwarePackageEntry> referencedEntries)
    {
        var all = new List<SoftwarePackageEntry>();
        if (!localEntries.IsDefaultOrEmpty) { all.AddRange(localEntries); }
        if (compose && !referencedEntries.IsDefaultOrEmpty) { all.AddRange(referencedEntries); }

        if (all.Count == 0)
        {
            return;
        }

        var dedup = new Dictionary<string, SoftwarePackageEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in all)
        {
            var key = $"{entry.Owner}/{entry.Name}";
            if (!dedup.ContainsKey(key))
            {
                dedup[key] = entry;
            }
        }

        var ordered = dedup.Values
            .OrderBy(static e => e.Owner, StringComparer.Ordinal)
            .ThenBy(static e => e.Name, StringComparer.Ordinal)
            .ToArray();

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(assemblyName);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using IntoChat.Software;");
        sb.AppendLine("using Microsoft.Extensions.Configuration;");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();
        sb.Append("public static class CompiledSoftwareCatalog_").AppendLine(safeAsm);
        sb.AppendLine("{");
        sb.AppendLine("    public static IReadOnlyList<SoftwareDescriptor> All { get; } = new SoftwareDescriptor[]");
        sb.AppendLine("    {");
        for (var i = 0; i < ordered.Length; i++)
        {
            sb.Append("        ").Append(ordered[i].FullyQualifiedType).AppendLine(".Descriptor,");
        }
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    public static IReadOnlyList<SoftwareManifest> AllManifests { get; } = new SoftwareManifest[]");
        sb.AppendLine("    {");
        for (var i = 0; i < ordered.Length; i++)
        {
            sb.Append("        ").Append(ordered[i].FullyQualifiedType).AppendLine(".Descriptor.ToManifest(),");
        }
        sb.AppendLine("    };");
        sb.AppendLine();
        sb.AppendLine("    public static void ConfigureAllServices(IServiceCollection services, IConfiguration configuration)");
        sb.AppendLine("    {");
        for (var i = 0; i < ordered.Length; i++)
        {
            sb.Append("        ").Append(ordered[i].FullyQualifiedType).AppendLine(".Descriptor.ConfigureServices(services, configuration);");
        }
        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.SoftwareCatalog.g.cs", sb.ToString());
    }

    private sealed record SoftwarePackageEntry(
        string Owner,
        string Name,
        string Version,
        string FullyQualifiedType);
}
