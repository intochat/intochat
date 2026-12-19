using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Neurons;

internal sealed record DiscoveredType(string TypeDisplay, bool IsValueType, bool IsEnum)
{
    public string TypeDisplay { get; } = TypeDisplay;
    public bool IsValueType { get; } = IsValueType;
    public bool IsEnum { get; } = IsEnum;
}

internal sealed record InspectedItem(
    string TypeDisplay,
    bool IsInterface,
    bool IsValueType,
    bool IsEnum,
    bool RegisterJsonType,
    ContractProxySpec? Proxy,
    EquatableArray<DiscoveredType> ReferencedTypes)
{
    public string TypeDisplay { get; } = TypeDisplay;
    public bool IsInterface { get; } = IsInterface;
    public bool IsValueType { get; } = IsValueType;
    public bool IsEnum { get; } = IsEnum;
    public bool RegisterJsonType { get; } = RegisterJsonType;
    public ContractProxySpec? Proxy { get; } = Proxy;
    public EquatableArray<DiscoveredType> ReferencedTypes { get; } = ReferencedTypes;
}

internal static class AotJsonMetadataEmitter
{
    private const string InterfaceDependencyFlags =
        "DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces";

    private const string TypeDependencyFlags =
        "DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields | DynamicallyAccessedMemberTypes.Interfaces";

    public static ImmutableArray<DiscoveredType> CollectReferencedTypes(
        INamedTypeSymbol symbol,
        Compilation compilation,
        bool isContractInterface,
        bool isDataRecordOrDto,
        bool hasOrleans)
    {
        var referenced = ImmutableArray.CreateBuilder<DiscoveredType>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        if (isContractInterface)
        {
            foreach (var iface in symbol.AllInterfaces.Add(symbol))
            {
                foreach (var m in iface.GetMembers().OfType<IMethodSymbol>())
                {
                    CollectJsonTypes(m.ReturnType, compilation, hasOrleans, referenced, visited, 0);
                    foreach (var p in m.Parameters)
                    {
                        CollectJsonTypes(p.Type, compilation, hasOrleans, referenced, visited, 0);
                    }
                }
            }
        }
        else if (isDataRecordOrDto)
        {
            CollectJsonTypes(symbol, compilation, hasOrleans, referenced, visited, 0);
        }

        return referenced.ToImmutable();
    }

    private static void CollectJsonTypes(
        ITypeSymbol? type,
        Compilation compilation,
        bool hasOrleans,
        ImmutableArray<DiscoveredType>.Builder output,
        HashSet<string> visited,
        int depth)
    {
        if (type is null || depth > 5) { return; }
        if (type is IArrayTypeSymbol arr) { CollectJsonTypes(arr.ElementType, compilation, hasOrleans, output, visited, depth + 1); return; }
        if (type is not INamedTypeSymbol named) { return; }
        if (named.IsGenericType)
        {
            foreach (var arg in named.TypeArguments) { CollectJsonTypes(arg, compilation, hasOrleans, output, visited, depth + 1); }
            return;
        }
        if (!IsEligibleJsonNamedType(named, compilation, hasOrleans)) { return; }
        var display = named.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat);
        if (!visited.Add(display)) { return; }

        output.Add(new DiscoveredType(display, named.IsValueType, named.TypeKind == TypeKind.Enum));
        if (named.TypeKind == TypeKind.Enum) { return; }
        foreach (var prop in named.GetMembers().OfType<IPropertySymbol>())
        {
            if (!prop.IsStatic && prop.DeclaredAccessibility == Accessibility.Public)
            {
                CollectJsonTypes(prop.Type, compilation, hasOrleans, output, visited, depth + 1);
            }
        }
    }

    private static bool IsEligibleJsonNamedType(INamedTypeSymbol named, Compilation compilation, bool hasOrleans)
    {
        if (named.SpecialType != SpecialType.None
            || named.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Enum)
            || named.IsAbstract || named.IsStatic || named.IsRefLikeType)
        {
            return false;
        }
        var full = Rules.FullName(named);
        if (full.StartsWith("System.", StringComparison.Ordinal) || full.StartsWith("Microsoft.", StringComparison.Ordinal) || full.StartsWith("Orleans.", StringComparison.Ordinal))
        {
            return false;
        }
        if (!SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, compilation.Assembly) || !compilation.IsSymbolAccessibleWithin(named, compilation.Assembly))
        {
            return false;
        }
        for (var outer = named.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            if (outer.IsGenericType || !compilation.IsSymbolAccessibleWithin(outer, compilation.Assembly)) { return false; }
        }
        return !ImplementsServiceOrGrain(named, hasOrleans);
    }

    public static bool ImplementsServiceOrGrain(INamedTypeSymbol symbol, bool hasOrleans)
    {
        if (Rules.DerivesFrom(symbol, Rules.ModuleType) || Rules.DerivesFrom(symbol, Rules.NeuronType)) { return true; }
        if (!hasOrleans) { return false; }
        if (Rules.DerivesFrom(symbol, "Orleans.Grain")) { return true; }
        return symbol.AllInterfaces.Any(static iface =>
            iface.Name.StartsWith("IGrainWith", StringComparison.Ordinal)
            || iface.Name is "ISystemTarget" or "IStartupTask" or "ILifecycleParticipant");
    }

    public static string EmitSource(IReadOnlyList<InspectedItem> items, bool hasProxy, string assemblyName)
    {
        var dynamicDeps = CollectDependencies(items);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Diagnostics.CodeAnalysis;");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        sb.AppendLine();
        sb.AppendLine("namespace System.Runtime.CompilerServices;");
        sb.AppendLine();

        if (hasProxy) { AotProxyEmitter.AppendProxyClasses(sb, items); }
        AppendRootClass(sb, items, dynamicDeps, hasProxy, assemblyName);
        return sb.ToString();
    }

    private static Dictionary<string, bool> CollectDependencies(IReadOnlyList<InspectedItem> items)
    {
        var dynamicDeps = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            dynamicDeps[item.TypeDisplay] = item.IsInterface;
            foreach (var disc in item.ReferencedTypes)
            {
                if (!dynamicDeps.ContainsKey(disc.TypeDisplay)) { dynamicDeps[disc.TypeDisplay] = false; }
            }
        }
        return dynamicDeps;
    }

    private static void AppendRootClass(
        StringBuilder sb,
        IReadOnlyList<InspectedItem> items,
        Dictionary<string, bool> dynamicDeps,
        bool hasProxy,
        string assemblyName)
    {
        var rootClassName = "AotRoot_" + AnalyzerSymbolHelpers.SanitizeIdentifier(assemblyName);
        sb.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
        sb.Append("internal static class ").AppendLine(rootClassName);
        sb.AppendLine("{");
        foreach (var kv in dynamicDeps.OrderBy(static x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("    [DynamicDependency(").Append(kv.Value ? InterfaceDependencyFlags : TypeDependencyFlags)
                .Append(", typeof(").Append(kv.Key).AppendLine("))]");
        }
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("    internal static void Initialize()");
        sb.AppendLine("    {");
        if (hasProxy) { AotProxyEmitter.AppendProxyRegistrations(sb, items); }
        sb.AppendLine("    }");
        sb.AppendLine("}");
    }
}
