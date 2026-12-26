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
        var entries = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        var env = context.CompilationProvider.Select(static (comp, _) => BuildEnv(comp));

        context.RegisterSourceOutput(
            entries.Combine(env),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right));
    }

    private static GeneratorEnv BuildEnv(Compilation compilation)
    {
        var hasBridge = compilation.GetTypeByMetadataName("IntoChat.Invocation.ContractGrainBridge") is not null;
        var hasGrainFactory = compilation.GetTypeByMetadataName("Orleans.IGrainFactory") is not null;
        var hasDi = compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions") is not null;
        var hasInMemoryState = compilation.GetTypeByMetadataName("IntoChat.Sdk.Orleans.InMemoryPersistentState`1") is not null
            || compilation.GetTypeByMetadataName("IntoChat.InMemoryPersistentState`1") is not null;
        return new GeneratorEnv(
            compilation.AssemblyName ?? "Assembly",
            hasBridge && hasDi,
            hasGrainFactory,
            hasInMemoryState);
    }

    private static BridgeEntry? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || symbol.IsAbstract
            || symbol.IsGenericType
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
            || !IsAccessible(symbol))
        {
            return null;
        }

        if (InheritsFromOrleansGrain(symbol))
        {
            return InspectGrain(symbol);
        }

        return InspectNonGrainNeuron(symbol);
    }

    private static BridgeEntry? InspectGrain(INamedTypeSymbol symbol)
    {
        var grainInterfaces = symbol.AllInterfaces
            .Where(static i => !i.IsGenericType
                && i.AllInterfaces.Any(static b => b.ToDisplayString() == "Orleans.IGrainWithStringKey")
                && i.ToDisplayString() != "Orleans.IGrainWithStringKey")
            .ToArray();

        if (grainInterfaces.Length == 0) { return null; }

        var alias = ResolveAlias(symbol);
        var bindings = new List<ContractBinding>();
        foreach (var grainIface in grainInterfaces)
        {
            var grainIfaceDisplay = grainIface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            foreach (var contract in grainIface.AllInterfaces.Add(grainIface))
            {
                if (contract.IsGenericType || !IsDiscoverableContract(contract)) { continue; }
                var contractAlias = alias ?? ResolveContractAlias(contract);
                if (string.IsNullOrWhiteSpace(contractAlias)) { continue; }
                bindings.Add(new ContractBinding(
                    contract.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    grainIfaceDisplay,
                    contractAlias!));
            }
        }

        if (bindings.Count == 0) { return null; }
        var ctorExpr = BuildDirectConstructorExpr(symbol);
        if (ctorExpr is null) { return null; }

        return new BridgeEntry(
            symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            symbol.ToDisplayString(),
            IsGrain: true,
            IsStateless: false,
            ctorExpr,
            bindings.Distinct().ToArray());
    }

    private static BridgeEntry? InspectNonGrainNeuron(INamedTypeSymbol symbol)
    {
        var neuronAttr = symbol.GetAttributes().FirstOrDefault(static a =>
            a.AttributeClass?.ToDisplayString() == "IntoChat.Neurons.NeuronAttribute");
        if (neuronAttr is null || neuronAttr.ConstructorArguments.Length == 0) { return null; }

        var bridgeEnabled = true;
        var stateless = false;
        foreach (var named in neuronAttr.NamedArguments)
        {
            if (named.Key == "Bridge" && named.Value.Value is bool b) { bridgeEnabled = b; }
            if (named.Key == "Stateless" && named.Value.Value is bool s) { stateless = s; }
        }

        if (!bridgeEnabled) { return null; }

        var alias = neuronAttr.ConstructorArguments[0].Value as string;
        if (string.IsNullOrWhiteSpace(alias)) { return null; }

        var bindings = new List<ContractBinding>();
        foreach (var iface in symbol.AllInterfaces)
        {
            if (iface.IsGenericType || !IsDiscoverableContract(iface)) { continue; }
            bindings.Add(new ContractBinding(
                iface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                null,
                alias!.Trim()));
        }

        if (bindings.Count == 0) { return null; }
        var ctorExpr = BuildDirectConstructorExpr(symbol);
        if (ctorExpr is null) { return null; }

        return new BridgeEntry(
            symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            symbol.ToDisplayString(),
            IsGrain: false,
            IsStateless: stateless,
            ctorExpr,
            bindings.Distinct().ToArray());
    }

    private static string? BuildDirectConstructorExpr(INamedTypeSymbol symbol)
    {
        var ctors = symbol.InstanceConstructors
            .Where(static c => !c.IsStatic && c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal)
            .OrderByDescending(static c => c.DeclaredAccessibility == Accessibility.Public)
            .ThenByDescending(static c => c.Parameters.Length)
            .ToArray();
        if (ctors.Length == 0) { return null; }

        var ctor = ctors[0];
        var args = new List<string>(ctor.Parameters.Length);
        foreach (var p in ctor.Parameters)
        {
            var rawType = p.Type.WithNullableAnnotation(NullableAnnotation.None);
            var fullType = rawType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var bare = rawType.ToDisplayString();

            if (bare is "DigitalBrain.NeuronId" or "IntoChat.NeuronId")
            {
                args.Add("id");
                continue;
            }

            if (bare == "System.IServiceProvider")
            {
                args.Add("sp");
                continue;
            }

            if (rawType is INamedTypeSymbol named && named.IsGenericType)
            {
                var def = named.OriginalDefinition.ToDisplayString();
                if (def == "Orleans.Runtime.IPersistentState<TState>" && named.TypeArguments.Length == 1)
                {
                    var stateDisplay = named.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    args.Add($"new InMemoryPersistentState<{stateDisplay}>()");
                    continue;
                }

                if (def == "System.Collections.Generic.IEnumerable<T>" && named.TypeArguments.Length == 1)
                {
                    var itemDisplay = named.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    args.Add($"sp.GetServices<{itemDisplay}>()");
                    continue;
                }
            }

            if (p.HasExplicitDefaultValue && (rawType.SpecialType is SpecialType.System_String or SpecialType.System_Boolean or SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Double))
            {
                args.Add(FormatDefaultLiteral(p));
                continue;
            }

            var isOptional = p.HasExplicitDefaultValue || p.NullableAnnotation == NullableAnnotation.Annotated;
            args.Add(isOptional ? $"sp.GetService<{fullType}>()" : $"sp.GetRequiredService<{fullType}>()");
        }

        var typeDisplay = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return $"new {typeDisplay}({string.Join(", ", args)})";
    }

    private static string FormatDefaultLiteral(IParameterSymbol p)
    {
        if (p.ExplicitDefaultValue is null) { return "null"; }
        if (p.ExplicitDefaultValue is string s) { return SymbolDisplay.FormatLiteral(s, quote: true); }
        if (p.ExplicitDefaultValue is bool b) { return b ? "true" : "false"; }
        return Convert.ToString(p.ExplicitDefaultValue, System.Globalization.CultureInfo.InvariantCulture) ?? "default";
    }

    private static bool IsAccessible(INamedTypeSymbol symbol)
    {
        for (var cur = symbol; cur is not null; cur = cur.ContainingType)
        {
            if (cur.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal) || cur.IsGenericType)
            {
                return false;
            }
        }
        return true;
    }

    private static bool InheritsFromOrleansGrain(INamedTypeSymbol symbol)
    {
        for (var cur = symbol.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == "Orleans.Grain") { return true; }
        }
        return false;
    }

    private static string? ResolveAlias(INamedTypeSymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            var name = attr.AttributeClass?.ToDisplayString();
            if (name is "IntoChat.Sdk.UI.Screens.ScreenAttribute" or "IntoChat.Sdk.UI.ScreenAttribute" or "IntoChat.UI.ScreenAttribute" or "Orleans.GrainTypeAttribute" or "IntoChat.Neurons.NeuronAttribute"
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
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.DefaultNeuronKeyAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.ConnectionContractAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.Contracts.EntityContractAttribute")
            || OsSymbolHelpers.HasAttribute(iface, "IntoChat.CapabilityAttribute")
            || iface.ToDisplayString() is "IntoChat.Sdk.UI.Screens.IScreen" or "IntoChat.Sdk.UI.IScreen" or "IntoChat.UI.IScreen";

    private static void Emit(
        SourceProductionContext context,
        ImmutableArray<BridgeEntry> entries,
        GeneratorEnv env)
    {
        if (!env.Enabled || entries.IsDefaultOrEmpty) { return; }

        var eligible = entries
            .Where(e => !e.IsGrain || env.HasGrainFactory)
            .OrderBy(static e => e.ClassDisplay, StringComparer.Ordinal)
            .ToArray();
        if (eligible.Length == 0) { return; }

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(env.AssemblyName);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        if (env.HasInMemoryState)
        {
            sb.AppendLine("using IntoChat;");
            sb.AppendLine("using IntoChat.Sdk.Orleans;");
        }
        sb.AppendLine("using IntoChat.Invocation;");
        sb.AppendLine("using Microsoft.Extensions.DependencyInjection;");
        if (env.HasGrainFactory) { sb.AppendLine("using IGrainFactory = Orleans.IGrainFactory;"); }
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();
        sb.AppendLine("[CompilerGenerated]");
        sb.Append("internal static class ContractGrainBridge_").AppendLine(safeAsm);
        sb.AppendLine("{");
        sb.AppendLine("#pragma warning disable CA2255");
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("#pragma warning restore CA2255");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");

        foreach (var entry in eligible)
        {
            var prefixLit = SymbolDisplay.FormatLiteral(entry.ClassPrefix, quote: true);
            foreach (var binding in entry.Bindings)
            {
                var aliasLit = SymbolDisplay.FormatLiteral(binding.Alias, quote: true);
                if (entry.IsGrain)
                {
                    sb.Append("        ContractGrainBridge.Register<").Append(binding.ContractDisplay).AppendLine(">(");
                    sb.Append("            ").Append(aliasLit).AppendLine(",");
                    sb.Append("            static (sp, id) => sp.GetRequiredService<IGrainFactory>().GetGrain<").Append(binding.GrainInterfaceDisplay).Append(">(id.ToString(), ").Append(prefixLit).AppendLine("),");
                    sb.Append("            static (sp, id) => ").Append(entry.DirectCtorExpr).AppendLine(");");
                }
                else if (entry.IsStateless)
                {
                    sb.Append("        ContractGrainBridge.RegisterStateless<").Append(binding.ContractDisplay).AppendLine(">(");
                    sb.Append("            ").Append(aliasLit).AppendLine(",");
                    sb.Append("            static (sp, id) => ").Append(entry.DirectCtorExpr).AppendLine(");");
                }
                else
                {
                    sb.Append("        ContractGrainBridge.Register<").Append(binding.ContractDisplay).AppendLine(">(");
                    sb.Append("            ").Append(aliasLit).AppendLine(",");
                    sb.AppendLine("            null,");
                    sb.Append("            static (sp, id) => ").Append(entry.DirectCtorExpr).AppendLine(");");
                }
            }
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.ContractGrainBridge.g.cs", sb.ToString());
    }

    private sealed record GeneratorEnv(string AssemblyName, bool Enabled, bool HasGrainFactory, bool HasInMemoryState);
    private sealed record ContractBinding(string ContractDisplay, string? GrainInterfaceDisplay, string Alias);
    private sealed record BridgeEntry(string ClassDisplay, string ClassPrefix, bool IsGrain, bool IsStateless, string DirectCtorExpr, ContractBinding[] Bindings);
}
