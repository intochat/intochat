using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Signals;

[Generator(LanguageNames.CSharp)]
public sealed class SignalJsonResolverGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var roots = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax and (ClassDeclarationSyntax or RecordDeclarationSyntax or InterfaceDeclarationSyntax),
                static (ctx, ct) => CollectRoots(ctx, ct))
            .Where(static list => !list.IsDefaultOrEmpty)
            .Collect();

        context.RegisterSourceOutput(
            roots.Combine(context.CompilationProvider),
            static (spc, pair) => Execute(spc, pair.Left, pair.Right));
    }

    private static ImmutableArray<ITypeSymbol> CollectRoots(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        var comp = ctx.SemanticModel.Compilation;
        if (ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, ct) is not INamedTypeSymbol symbol
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, comp.Assembly)
            || symbol.IsGenericType
            || !IsAccessible(symbol, comp)
            || IsSpecNamespace(symbol))
        {
            return ImmutableArray<ITypeSymbol>.Empty;
        }

        if (symbol.TypeKind == TypeKind.Class && !symbol.IsAbstract)
        {
            var builder = ImmutableArray.CreateBuilder<ITypeSymbol>();
            if (InheritsFrom(symbol, "DigitalBrain.Signal"))
            {
                builder.Add(symbol);
            }

            foreach (var ctor in symbol.InstanceConstructors)
            {
                foreach (var p in ctor.Parameters)
                {
                    if (p.Type is INamedTypeSymbol named
                        && named.IsGenericType
                        && OsSymbolHelpers.FullName(named.OriginalDefinition) == "Orleans.Runtime.IPersistentState`1"
                        && named.TypeArguments.Length == 1)
                    {
                        builder.Add(named.TypeArguments[0]);
                    }
                }
            }

            return builder.Count > 0 ? builder.ToImmutable() : ImmutableArray<ITypeSymbol>.Empty;
        }

        if (symbol.TypeKind == TypeKind.Interface && IsDiscoverableContract(symbol))
        {
            var builder = ImmutableArray.CreateBuilder<ITypeSymbol>();
            foreach (var m in symbol.GetMembers().OfType<IMethodSymbol>().Where(static m => m.MethodKind == MethodKind.Ordinary && !m.IsStatic && !m.IsGenericMethod))
            {
                foreach (var p in m.Parameters)
                {
                    if (p.RefKind == RefKind.None && p.Type.ToDisplayString() != "System.Threading.CancellationToken")
                    {
                        builder.Add(p.Type);
                    }
                }

                if (UnwrapReturnType(m.ReturnType) is { } ret)
                {
                    builder.Add(ret);
                }
            }
            return builder.ToImmutable();
        }

        return ImmutableArray<ITypeSymbol>.Empty;
    }

    private static void Execute(SourceProductionContext spc, ImmutableArray<ImmutableArray<ITypeSymbol>> rootGroups, Compilation comp)
    {
        if (string.Equals(comp.AssemblyName, "IntoChat.Generators", StringComparison.Ordinal)) { return; }
        var helpers = comp.GetTypeByMetadataName("IntoChat.Invocation.AotJsonConverters");
        var protocol = comp.GetTypeByMetadataName("IntoChat.Invocation.RuntimeProtocol");
        if (helpers is null || protocol is null || !comp.IsSymbolAccessibleWithin(helpers, comp.Assembly)) { return; }

        var queue = new Queue<ITypeSymbol>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<JsonTypeEntry>();

        foreach (var group in rootGroups)
        {
            foreach (var root in group) { Enqueue(root, queue, visited); }
        }

        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            if (TryBuildEntry(type, comp, queue, visited) is { } entry)
            {
                entries.Add(entry);
            }
        }

        if (entries.Count == 0) { return; }
        var source = SignalJsonResolverEmitter.Emit(comp.AssemblyName ?? "Assembly", entries);
        spc.AddSource("IntoChat.SignalJsonResolver.g.cs", source);
    }

    private static void Enqueue(ITypeSymbol type, Queue<ITypeSymbol> queue, HashSet<string> visited)
    {
        var stripped = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        if (stripped is ITypeParameterSymbol || stripped.IsRefLikeType) { return; }
        var key = stripped.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        if (visited.Add(key)) { queue.Enqueue(stripped); }
    }

    private static JsonTypeEntry? TryBuildEntry(ITypeSymbol type, Compilation comp, Queue<ITypeSymbol> queue, HashSet<string> visited)
    {
        if (!IsFullyAccessible(type, comp) || IsBuiltInOrSkipped(type)) { return null; }
        var display = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        if (type is IArrayTypeSymbol arr)
        {
            if (arr.Rank != 1 || !IsFullyAccessible(arr.ElementType, comp)) { return null; }
            Enqueue(arr.ElementType, queue, visited);
            return new JsonTypeEntry(JsonEntryKind.Array, display, arr.ElementType.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), [], [], []);
        }

        if (type is not INamedTypeSymbol named) { return null; }
        var origName = OsSymbolHelpers.FullName(named.OriginalDefinition);

        if (origName == "System.Nullable`1" && named.TypeArguments.Length == 1 && named.TypeArguments[0].IsValueType)
        {
            var inner = named.TypeArguments[0];
            Enqueue(inner, queue, visited);
            return new JsonTypeEntry(JsonEntryKind.Nullable, display, inner.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), [], [], []);
        }

        if (origName is "System.Collections.Generic.List`1" or "System.Collections.Generic.IReadOnlyList`1" && named.TypeArguments.Length == 1)
        {
            var inner = named.TypeArguments[0];
            Enqueue(inner, queue, visited);
            var kind = origName.Contains("IReadOnlyList") ? JsonEntryKind.ReadOnlyList : JsonEntryKind.List;
            return new JsonTypeEntry(kind, display, inner.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), [], [], []);
        }

        if (origName is "System.Collections.Generic.Dictionary`2" or "System.Collections.Generic.IReadOnlyDictionary`2"
            && named.TypeArguments.Length == 2
            && named.TypeArguments[0].SpecialType == SpecialType.System_String)
        {
            var valType = named.TypeArguments[1];
            Enqueue(valType, queue, visited);
            var kind = origName.Contains("IReadOnlyDictionary") ? JsonEntryKind.ReadOnlyStringDict : JsonEntryKind.StringDict;
            return new JsonTypeEntry(kind, display, valType.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), [], [], []);
        }

        if (named.TypeKind == TypeKind.Enum)
        {
            var isStringEnum = HasJsonStringEnumConverter(named);
            return new JsonTypeEntry(isStringEnum ? JsonEntryKind.StringEnum : JsonEntryKind.Enum, display, "", [], [], []);
        }

        if (named.IsAbstract || named.IsStatic || named.TypeKind is not (TypeKind.Class or TypeKind.Struct))
        {
            return null;
        }

        if (HasJsonConverterAttribute(named))
        {
            return TryGetAccessibleJsonConverterType(named, comp) is { } converterDisplay
                ? new JsonTypeEntry(JsonEntryKind.CustomConverter, display, converterDisplay, [], [], [])
                : null;
        }

        var props = CollectReadableProperties(named, comp);
        var ctor = SelectConstructor(named, props, comp);
        if (ctor is null) { return null; }

        var ctorArgs = new List<JsonCtorArg>();
        var ctorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in ctor.Parameters)
        {
            if (p.RefKind != RefKind.None || !IsFullyAccessible(p.Type, comp)) { return null; }
            Enqueue(p.Type, queue, visited);
            var pType = p.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var matchedProp = props.FirstOrDefault(pr => string.Equals(pr.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            var jsonName = matchedProp?.JsonName ?? p.Name;
            ctorArgs.Add(new JsonCtorArg(p.Name, jsonName, pType, FormatDefaultExpr(p, pType)));
            ctorNames.Add(p.Name);
        }

        var initProps = new List<JsonPropEntry>();
        var mutableSet = new List<JsonPropEntry>();
        foreach (var pr in props)
        {
            Enqueue(pr.TypeSymbol, queue, visited);
            if (ctorNames.Contains(pr.Name)) { continue; }
            if (pr.IsRequired || pr.HasAccessibleInitSetter) { initProps.Add(pr); }
            else if (pr.HasPublicNonInitSetter) { mutableSet.Add(pr); }
        }

        var hasZeroArgCtor = named.IsValueType
            || named.InstanceConstructors.Any(c => !c.IsStatic && c.Parameters.Length == 0 && comp.IsSymbolAccessibleWithin(c, comp.Assembly));

        return new JsonTypeEntry(JsonEntryKind.Object, display, "", ctorArgs, props, initProps, mutableSet, named.IsValueType, hasZeroArgCtor);
    }

    private static List<JsonPropEntry> CollectReadableProperties(INamedTypeSymbol type, Compilation comp)
    {
        var list = new List<JsonPropEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var cur = type; cur is not null && cur.SpecialType != SpecialType.System_Object; cur = cur.BaseType)
        {
            foreach (var p in cur.GetMembers().OfType<IPropertySymbol>())
            {
                if (p.IsStatic || p.IsIndexer || p.GetMethod is null || !comp.IsSymbolAccessibleWithin(p.GetMethod, comp.Assembly)
                    || HasJsonIgnoreAlways(p) || !IsFullyAccessible(p.Type, comp) || !seen.Add(p.Name))
                {
                    continue;
                }

                var explicitName = GetJsonPropertyName(p);
                var pType = p.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var hasNonInitSet = p.SetMethod is { IsInitOnly: false } setter && comp.IsSymbolAccessibleWithin(setter, comp.Assembly);
                var hasInitSet = p.SetMethod is { IsInitOnly: true } initSetter && comp.IsSymbolAccessibleWithin(initSetter, comp.Assembly);
                list.Add(new JsonPropEntry(p.Name, explicitName ?? p.Name, explicitName is not null, pType, p.Type, p.IsRequired, hasNonInitSet, hasInitSet));
            }
        }
        return list;
    }

    private static IMethodSymbol? SelectConstructor(INamedTypeSymbol type, List<JsonPropEntry> props, Compilation comp)
    {
        var propNames = new HashSet<string>(props.Select(static p => p.Name), StringComparer.OrdinalIgnoreCase);
        var ctors = type.InstanceConstructors
            .Where(c => !c.IsStatic && comp.IsSymbolAccessibleWithin(c, comp.Assembly) && c.Parameters.All(p => p.RefKind == RefKind.None && IsFullyAccessible(p.Type, comp)))
            .ToArray();
        if (ctors.Length == 0) { return null; }

        if (ctors.FirstOrDefault(static c => OsSymbolHelpers.HasAttribute(c, "System.Text.Json.Serialization.JsonConstructorAttribute")) is { } explicitCtor)
        {
            return explicitCtor;
        }

        var matching = ctors
            .Where(c => c.Parameters.Length > 0 && c.Parameters.All(p => propNames.Contains(p.Name)))
            .OrderByDescending(static c => c.Parameters.Length)
            .FirstOrDefault();
        return matching ?? ctors.FirstOrDefault(static c => c.Parameters.Length == 0);
    }

    private static string FormatDefaultExpr(IParameterSymbol p, string typeDisplay)
    {
        if (!p.HasExplicitDefaultValue || p.ExplicitDefaultValue is null) { return $"default({typeDisplay})!"; }
        return p.ExplicitDefaultValue switch
        {
            bool b => b ? "true" : "false",
            string s => SymbolDisplay.FormatLiteral(s, quote: true),
            char ch => SymbolDisplay.FormatLiteral(ch, quote: true),
            float f => f.ToString("R", CultureInfo.InvariantCulture) + "f",
            double d => d.ToString("R", CultureInfo.InvariantCulture) + "d",
            decimal m => m.ToString(CultureInfo.InvariantCulture) + "m",
            long l => l.ToString(CultureInfo.InvariantCulture) + "L",
            ulong u => u.ToString(CultureInfo.InvariantCulture) + "UL",
            IFormattable num => $"unchecked(({typeDisplay}){num.ToString(null, CultureInfo.InvariantCulture)})",
            _ => $"default({typeDisplay})!",
        };
    }

    private static ITypeSymbol? UnwrapReturnType(ITypeSymbol ret)
    {
        if (ret.SpecialType == SpecialType.System_Void) { return null; }
        if (ret is INamedTypeSymbol named)
        {
            var orig = OsSymbolHelpers.FullName(named.OriginalDefinition);
            if (orig is "System.Threading.Tasks.Task" or "System.Threading.Tasks.ValueTask") { return null; }
            if (orig is "System.Threading.Tasks.Task`1" or "System.Threading.Tasks.ValueTask`1" or "System.Collections.Generic.IAsyncEnumerable`1"
                && named.TypeArguments.Length == 1)
            {
                return named.TypeArguments[0];
            }
        }
        return ret;
    }

    private static bool IsBuiltInOrSkipped(ITypeSymbol type)
    {
        if (type.SpecialType != SpecialType.None) { return true; }
        var full = type is INamedTypeSymbol n ? OsSymbolHelpers.FullName(n.OriginalDefinition) : type.ToDisplayString();
        if (full is "System.Guid" or "System.DateTimeOffset" or "System.TimeSpan" or "System.Uri"
            or "System.Text.Json.JsonElement" or "System.Text.Json.JsonDocument"
            or "IntoChat.BrainId" or "IntoChat.NeuronId" or "System.Type"
            or "System.Threading.CancellationToken")
        {
            return true;
        }

        if (full.StartsWith("System.Threading.", StringComparison.Ordinal)
            || full.StartsWith("System.IO.", StringComparison.Ordinal)
            || full.StartsWith("System.Reflection.", StringComparison.Ordinal)
            || full.StartsWith("System.Text.Json.Nodes.", StringComparison.Ordinal)
            || full.StartsWith("Orleans.", StringComparison.Ordinal))
        {
            return true;
        }

        return type is IArrayTypeSymbol arr && arr.ElementType.SpecialType is SpecialType.System_Byte or SpecialType.System_String or SpecialType.System_Int32 or SpecialType.System_Int64;
    }

    private static bool IsFullyAccessible(ITypeSymbol type, Compilation comp)
    {
        if (type is ITypeParameterSymbol || type is IPointerTypeSymbol || type is IFunctionPointerTypeSymbol || type.IsRefLikeType) { return false; }
        if (type is IArrayTypeSymbol arr) { return IsFullyAccessible(arr.ElementType, comp); }
        if (type is INamedTypeSymbol named)
        {
            if (!IsAccessible(named, comp)) { return false; }
            foreach (var arg in named.TypeArguments)
            {
                if (!IsFullyAccessible(arg, comp)) { return false; }
            }
        }
        return true;
    }

    private static bool IsAccessible(INamedTypeSymbol symbol, Compilation comp)
    {
        for (var cur = symbol; cur is not null; cur = cur.ContainingType)
        {
            if (!comp.IsSymbolAccessibleWithin(cur, comp.Assembly)) { return false; }
        }
        return true;
    }

    private static bool InheritsFrom(INamedTypeSymbol symbol, string baseFullName)
    {
        for (var cur = symbol.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == baseFullName) { return true; }
        }
        return false;
    }

    private static bool IsDiscoverableContract(INamedTypeSymbol symbol)
        => OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.NeuronAliasAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.DefaultNeuronTypeAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.DefaultNeuronKeyAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.ConnectionContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.EntityContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.CapabilityAttribute");

    private static bool IsSpecNamespace(INamedTypeSymbol symbol)
    {
        var ns = symbol.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return ns == "Specs"
            || ns.EndsWith(".Specs", StringComparison.Ordinal)
            || ns.Contains(".Specs.", StringComparison.Ordinal);
    }

    private static bool HasJsonConverterAttribute(INamedTypeSymbol symbol)
        => OsSymbolHelpers.HasAttribute(symbol, "System.Text.Json.Serialization.JsonConverterAttribute");

    private static string? TryGetAccessibleJsonConverterType(INamedTypeSymbol symbol, Compilation comp)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            if (OsSymbolHelpers.FullName(attr.AttributeClass) != "System.Text.Json.Serialization.JsonConverterAttribute"
                || attr.ConstructorArguments.Length == 0
                || attr.ConstructorArguments[0].Value is not INamedTypeSymbol conv
                || conv.IsAbstract
                || conv.IsGenericType
                || !IsAccessible(conv, comp))
            {
                continue;
            }

            var hasZeroArgCtor = conv.InstanceConstructors.Any(c =>
                !c.IsStatic
                && c.Parameters.Length == 0
                && comp.IsSymbolAccessibleWithin(c, comp.Assembly));
            if (!hasZeroArgCtor)
            {
                continue;
            }

            var expectedBase = $"System.Text.Json.Serialization.JsonConverter<{symbol.ToDisplayString()}>";
            for (var cur = conv.BaseType; cur is not null; cur = cur.BaseType)
            {
                if (cur.ToDisplayString() == expectedBase)
                {
                    return conv.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }
            }
        }

        return null;
    }

    private static bool HasJsonStringEnumConverter(INamedTypeSymbol symbol)
        => symbol.GetAttributes().Any(static a =>
            OsSymbolHelpers.FullName(a.AttributeClass) == "System.Text.Json.Serialization.JsonConverterAttribute"
            && a.ConstructorArguments.Length > 0
            && a.ConstructorArguments[0].Value is INamedTypeSymbol conv
            && conv.Name.Contains("JsonStringEnumConverter"));

    private static bool HasJsonIgnoreAlways(IPropertySymbol prop)
        => prop.GetAttributes().Any(static a =>
            OsSymbolHelpers.FullName(a.AttributeClass) == "System.Text.Json.Serialization.JsonIgnoreAttribute"
            && !a.NamedArguments.Any(static na => na.Key == "Condition" && na.Value.Value is int v && v != 1));

    private static string? GetJsonPropertyName(IPropertySymbol prop)
        => prop.GetAttributes()
            .FirstOrDefault(static a => OsSymbolHelpers.FullName(a.AttributeClass) == "System.Text.Json.Serialization.JsonPropertyNameAttribute" && a.ConstructorArguments.Length > 0)?
            .ConstructorArguments[0].Value as string;
}
