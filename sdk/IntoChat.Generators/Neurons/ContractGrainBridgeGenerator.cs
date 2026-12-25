using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Neurons;

[Generator(LanguageNames.CSharp)]
public sealed class ContractGrainBridgeGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var grains = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        var env = context.CompilationProvider.Select(static (comp, _) => BuildEnv(comp));

        context.RegisterSourceOutput(
            grains.Combine(env),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right));
    }

    private static GeneratorEnv BuildEnv(Compilation compilation)
    {
        var hasBridge = compilation.GetTypeByMetadataName("IntoChat.Invocation.ContractGrainBridge") is not null;
        var hasGrainFactory = compilation.GetTypeByMetadataName("Orleans.IGrainFactory") is not null;
        var hasDi = compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.ActivatorUtilities") is not null;
        var hasInMemoryState = compilation.GetTypeByMetadataName("IntoChat.InMemoryPersistentState`1") is not null;
        return new GeneratorEnv(
            compilation.AssemblyName ?? "Assembly",
            hasBridge && hasGrainFactory && hasDi,
            hasInMemoryState);
    }

    private static GrainBridgeEntry? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || symbol.IsAbstract
            || symbol.IsGenericType
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
            || !InheritsFromOrleansGrain(symbol))
        {
            return null;
        }

        // Find IGrainWithStringKey interface(s) implemented by this grain class
        var grainInterfaces = symbol.AllInterfaces
            .Where(static i => !i.IsGenericType
                && i.AllInterfaces.Any(static b => b.ToDisplayString() == "Orleans.IGrainWithStringKey")
                && i.ToDisplayString() != "Orleans.IGrainWithStringKey")
            .ToArray();

        if (grainInterfaces.Length == 0)
        {
            return null;
        }

        var alias = ResolveAlias(symbol);
        var stateType = FindPersistentStateType(symbol);
        var bindings = new List<ContractBinding>();

        foreach (var grainIface in grainInterfaces)
        {
            var grainIfaceDisplay = grainIface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var candidates = grainIface.AllInterfaces.Add(grainIface);
            foreach (var contract in candidates)
            {
                if (contract.IsGenericType || !IsDiscoverableContract(contract))
                {
                    continue;
                }

                var contractAlias = alias ?? ResolveContractAlias(contract);
                if (string.IsNullOrWhiteSpace(contractAlias))
                {
                    continue;
                }

                bindings.Add(new ContractBinding(
                    contract.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    grainIfaceDisplay,
                    contractAlias!));
            }
        }

        if (bindings.Count == 0)
        {
            return null;
        }

        return new GrainBridgeEntry(
            symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            symbol.ToDisplayString(),
            stateType,
            bindings.Distinct().ToArray());
    }

    private static bool InheritsFromOrleansGrain(INamedTypeSymbol symbol)
    {
        for (var cur = symbol.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == "Orleans.Grain")
            {
                return true;
            }
        }

        return false;
    }

    private static string? ResolveAlias(INamedTypeSymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            var name = attr.AttributeClass?.ToDisplayString();
            if (name is "IntoChat.UI.ScreenAttribute" or "Orleans.GrainTypeAttribute" or "IntoChat.Neurons.NeuronAttribute"
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string raw
                && !string.IsNullOrWhiteSpace(raw))
            {
                return raw.Trim();
            }
        }

        return null;
    }

    private static string? ResolveContractAlias(INamedTypeSymbol contract)
    {
        foreach (var attr in contract.GetAttributes())
        {
            var name = attr.AttributeClass?.ToDisplayString();
            if (name is "IntoChat.Contracts.NeuronAliasAttribute" or "IntoChat.Contracts.DefaultNeuronTypeAttribute"
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string raw
                && !string.IsNullOrWhiteSpace(raw))
            {
                return raw.Trim();
            }
        }

        return null;
    }

    private static bool IsDiscoverableContract(INamedTypeSymbol iface)
        => OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.NeuronAliasAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.DefaultNeuronTypeAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.ConnectionContractAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.EntityContractAttribute")
            || iface.ToDisplayString() == "IntoChat.UI.IScreen";

    private static string? FindPersistentStateType(INamedTypeSymbol grainClass)
    {
        foreach (var ctor in grainClass.InstanceConstructors.Where(static c => c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal))
        {
            foreach (var p in ctor.Parameters)
            {
                if (p.Type is INamedTypeSymbol named
                    && named.IsGenericType
                    && named.OriginalDefinition.ToDisplayString() == "Orleans.Runtime.IPersistentState<TState>"
                    && named.TypeArguments.Length == 1)
                {
                    return named.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }
            }
        }

        return null;
    }

    private static void Emit(
        SourceProductionContext context,
        ImmutableArray<GrainBridgeEntry> entries,
        GeneratorEnv env)
    {
        if (!env.Enabled || entries.IsDefaultOrEmpty)
        {
            return;
        }

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(env.AssemblyName);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        sb.AppendLine("using IntoChat.Invocation;");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();
        sb.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
        sb.Append("internal static class ContractGrainBridge_").AppendLine(safeAsm);
        sb.AppendLine("{");
        sb.AppendLine("#pragma warning disable CA2255");
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("#pragma warning restore CA2255");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");

        foreach (var entry in entries.OrderBy(static e => e.GrainClassDisplay, StringComparer.Ordinal))
        {
            var prefixLit = SymbolDisplay.FormatLiteral(entry.GrainClassPrefix, quote: true);
            foreach (var binding in entry.Bindings)
            {
                var aliasLit = SymbolDisplay.FormatLiteral(binding.Alias, quote: true);
                var inMemExpr = entry.PersistentStateTypeDisplay is not null && env.HasInMemoryState
                    ? $"static (sp, _) => ActivatorUtilities.CreateInstance<{entry.GrainClassDisplay}>(sp, new global::IntoChat.InMemoryPersistentState<{entry.PersistentStateTypeDisplay}>())"
                    : $"static (sp, _) => ActivatorUtilities.CreateInstance<{entry.GrainClassDisplay}>(sp)";

                sb.Append("        ContractGrainBridge.Register<").Append(binding.ContractDisplay).AppendLine(">(");
                sb.Append("            ").Append(aliasLit).AppendLine(",");
                sb.Append("            static (sp, id) => sp.GetRequiredService<global::Orleans.IGrainFactory>().GetGrain<").Append(binding.GrainInterfaceDisplay).Append(">(id.ToString(), ").Append(prefixLit).AppendLine("),");
                sb.Append("            ").Append(inMemExpr).AppendLine(");");
            }
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.ContractGrainBridge.g.cs", sb.ToString());
    }

    private sealed record GeneratorEnv(string AssemblyName, bool Enabled, bool HasInMemoryState);
    private sealed record ContractBinding(string ContractDisplay, string GrainInterfaceDisplay, string Alias);
    private sealed record GrainBridgeEntry(string GrainClassDisplay, string GrainClassPrefix, string? PersistentStateTypeDisplay, ContractBinding[] Bindings);
}
