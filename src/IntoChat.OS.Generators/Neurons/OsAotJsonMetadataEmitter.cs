using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace IntoChat.OS.Generators.Neurons;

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
    bool PreserveMethods,
    ContractProxySpec? Proxy,
    EquatableArray<DiscoveredType> ReferencedTypes)
{
    public string TypeDisplay { get; } = TypeDisplay;
    public bool IsInterface { get; } = IsInterface;
    public bool IsValueType { get; } = IsValueType;
    public bool IsEnum { get; } = IsEnum;
    public bool RegisterJsonType { get; } = RegisterJsonType;
    public bool PreserveMethods { get; } = PreserveMethods;
    public ContractProxySpec? Proxy { get; } = Proxy;
    public EquatableArray<DiscoveredType> ReferencedTypes { get; } = ReferencedTypes;
}

internal static class OsAotJsonMetadataEmitter
{
    private const string InterfaceDependencyFlags =
        "DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces";

    private const string TypeDependencyFlags =
        "DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields | DynamicallyAccessedMemberTypes.Interfaces";

    private const string NeuronDependencyFlags =
        TypeDependencyFlags + " | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods";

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
        var display = named.ToDisplayString(OsSymbolHelpers.BareTypeFormat);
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

        var full = OsSymbolHelpers.FullName(named);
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
        if (symbol.AllInterfaces.Any(static iface => OsSymbolHelpers.FullName(iface) == OsAotPreservationGenerator.IModuleType)
            || OsSymbolHelpers.DerivesFrom(symbol, OsAotPreservationGenerator.NeuronType))
        {
            return true;
        }

        if (!hasOrleans) { return false; }
        if (OsSymbolHelpers.DerivesFrom(symbol, "Orleans.Grain")) { return true; }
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

        if (hasProxy) { OsAotProxyEmitter.AppendProxyClasses(sb, items); }
        AppendRootClass(sb, items, dynamicDeps, hasProxy, assemblyName);
        return sb.ToString();
    }

    private static Dictionary<string, string> CollectDependencies(IReadOnlyList<InspectedItem> items)
    {
        var dynamicDeps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var flags = item.IsInterface ? InterfaceDependencyFlags : item.PreserveMethods ? NeuronDependencyFlags : TypeDependencyFlags;
            if (!dynamicDeps.TryGetValue(item.TypeDisplay, out var existing) || existing != NeuronDependencyFlags)
            {
                dynamicDeps[item.TypeDisplay] = flags;
            }

            foreach (var disc in item.ReferencedTypes)
            {
                if (!dynamicDeps.ContainsKey(disc.TypeDisplay)) { dynamicDeps[disc.TypeDisplay] = TypeDependencyFlags; }
            }
        }

        return dynamicDeps;
    }

    private static void AppendRootClass(
        StringBuilder sb,
        IReadOnlyList<InspectedItem> items,
        Dictionary<string, string> dynamicDeps,
        bool hasProxy,
        string assemblyName)
    {
        var rootClassName = "OsAotRoot_" + OsSymbolHelpers.SanitizeIdentifier(assemblyName);
        sb.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
        sb.Append("internal static class ").AppendLine(rootClassName);
        sb.AppendLine("{");
        foreach (var kv in dynamicDeps.OrderBy(static x => x.Key, StringComparer.Ordinal))
        {
            sb.Append("    [DynamicDependency(").Append(kv.Value)
                .Append(", typeof(").Append(kv.Key).AppendLine("))]");
        }

        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("    internal static void Initialize()");
        sb.AppendLine("    {");
        if (hasProxy) { OsAotProxyEmitter.AppendProxyRegistrations(sb, items); }
        sb.AppendLine("    }");
        sb.AppendLine("}");
    }
}
