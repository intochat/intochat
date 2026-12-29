using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Contracts;

[Generator(LanguageNames.CSharp)]
public sealed class AssemblyTypeRegistryGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax
                    or InterfaceDeclarationSyntax
                    or StructDeclarationSyntax
                    or RecordDeclarationSyntax
                    or EnumDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!.Value)
            .Collect();

        var env = context.CompilationProvider.Select(static (comp, _) =>
            (AssemblyName: comp.AssemblyName ?? "Assembly",
             Enabled: comp.GetTypeByMetadataName("IntoChat.Contracts.AssemblyTypeRegistry") is not null,
             HasBoxers: comp.GetTypeByMetadataName("IntoChat.Invocation.ReturnTypeBoxers") is not null));

        context.RegisterSourceOutput(
            types.Combine(env),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right.AssemblyName, pair.Right.Enabled, pair.Right.HasBoxers));
    }

    private static (string PreservedType, ImmutableArray<string> ExtraBoxers)? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol(context.Node, ct) is not INamedTypeSymbol symbol
            || symbol.IsGenericType
            || symbol.IsStatic
            || symbol.IsRefLikeType
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
            || !IsAccessible(symbol)
            || IsSpecOrTestSymbol(symbol)
            || InheritsFrom(symbol, "System.Exception")
            || InheritsFrom(symbol, "System.Reflection.DispatchProxy")
            || InheritsFrom(symbol, "System.Text.Json.Serialization.JsonConverter")
            || symbol.ToDisplayString() == "IntoChat.Contracts.PreservedType"
            || HasStaticAbstractMembers(symbol)
            || HasTrimAnnotationOnMembers(symbol))
        {
            return null;
        }

        var preserved = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var boxers = ImmutableArray.CreateBuilder<string>();
        if (symbol.TypeKind != TypeKind.Interface)
        {
            boxers.Add(preserved + "[]");
        }
        else
        {
            foreach (var member in symbol.GetMembers())
            {
                if (member is not IMethodSymbol { IsGenericMethod: false } method) { continue; }
                if (method.ReturnType is not INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } ret) { continue; }
                var open = ret.ConstructedFrom.ToDisplayString();
                if (open is not ("System.Threading.Tasks.Task<TResult>"
                    or "System.Threading.Tasks.ValueTask<TResult>"
                    or "System.Collections.Generic.IAsyncEnumerable<T>"))
                {
                    continue;
                }

                var arg = ret.TypeArguments[0];
                if (IsBoxableType(arg, compilation))
                {
                    boxers.Add(arg.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                }
            }
        }

        return (preserved, boxers.ToImmutable());
    }

    private static bool IsBoxableType(ITypeSymbol type, Compilation compilation)
    {
        if (type.SpecialType == SpecialType.System_Void
            || type.IsRefLikeType
            || type.TypeKind is TypeKind.TypeParameter or TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Error or TypeKind.Dynamic)
        {
            return false;
        }

        if (type is IArrayTypeSymbol arr)
        {
            return IsBoxableType(arr.ElementType, compilation);
        }

        if (type is INamedTypeSymbol named)
        {
            if (named.IsStatic || !compilation.IsSymbolAccessibleWithin(named, compilation.Assembly))
            {
                return false;
            }

            return !named.IsGenericType || named.TypeArguments.All(a => IsBoxableType(a, compilation));
        }

        return false;
    }

    private static bool HasStaticAbstractMembers(INamedTypeSymbol symbol)
        => symbol.TypeKind == TypeKind.Interface
            && symbol.AllInterfaces.Add(symbol).Any(static i => i.GetMembers().Any(static m => m.IsStatic && m.IsAbstract));

    private static bool HasTrimAnnotationOnMembers(INamedTypeSymbol symbol)
    {
        for (var cur = symbol; cur is not null; cur = cur.BaseType)
        {
            foreach (var member in cur.GetMembers())
            {
                if (member.GetAttributes().Any(static a => a.AttributeClass?.Name is "RequiresUnreferencedCodeAttribute" or "RequiresDynamicCodeAttribute" or "DynamicallyAccessedMembersAttribute"))
                {
                    return true;
                }
                if (member is IMethodSymbol m && m.Parameters.Any(static p => p.GetAttributes().Any(static a => a.AttributeClass?.Name == "DynamicallyAccessedMembersAttribute")))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool InheritsFrom(INamedTypeSymbol symbol, string baseFullName)
    {
        for (var cur = symbol; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == baseFullName) { return true; }
        }
        return false;
    }

    private static bool IsSpecOrTestSymbol(INamedTypeSymbol symbol)
    {
        var ns = symbol.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        if (ns == "Specs"
            || ns.EndsWith(".Specs", StringComparison.Ordinal)
            || ns.Contains(".Specs.", StringComparison.Ordinal)
            || ns.StartsWith("Xunit", StringComparison.OrdinalIgnoreCase)
            || ns.StartsWith("Reqnroll", StringComparison.OrdinalIgnoreCase)
            || ns.StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase)
            || ns.StartsWith("AutoGenerated", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (symbol.Name.IndexOf("AutoGenerated", StringComparison.OrdinalIgnoreCase) >= 0
            || symbol.Name.IndexOf("ReqnrollAssemblyHooks", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        for (var cur = symbol; cur is not null; cur = cur.BaseType)
        {
            if (IsTestFrameworkAssembly(cur.ContainingAssembly?.Name))
            {
                return true;
            }
        }

        foreach (var iface in symbol.AllInterfaces)
        {
            if (IsTestFrameworkAssembly(iface.ContainingAssembly?.Name))
            {
                return true;
            }
        }

        foreach (var attr in symbol.GetAttributes())
        {
            var attrName = attr.AttributeClass?.ToDisplayString();
            if (attrName is "Reqnroll.BindingAttribute" or "Xunit.CollectionAttribute"
                || IsTestFrameworkAssembly(attr.AttributeClass?.ContainingAssembly?.Name))
            {
                return true;
            }

            if (attrName == "System.CodeDom.Compiler.GeneratedCodeAttribute"
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string toolName
                && toolName.IndexOf("Reqnroll", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        foreach (var member in symbol.GetMembers())
        {
            foreach (var attr in member.GetAttributes())
            {
                if (IsTestFrameworkAssembly(attr.AttributeClass?.ContainingAssembly?.Name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsTestFrameworkAssembly(string? assemblyName)
        => !string.IsNullOrEmpty(assemblyName)
            && (assemblyName!.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
                || assemblyName.StartsWith("Reqnroll", StringComparison.OrdinalIgnoreCase)
                || assemblyName.StartsWith("Microsoft.Testing", StringComparison.OrdinalIgnoreCase));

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

    private static void Emit(
        SourceProductionContext context,
        ImmutableArray<(string PreservedType, ImmutableArray<string> ExtraBoxers)> items,
        string assemblyName,
        bool enabled,
        bool hasBoxers)
    {
        if (!enabled || items.IsDefaultOrEmpty) { return; }

        var preserved = items.Select(static i => i.PreservedType).Distinct(StringComparer.Ordinal).OrderBy(static t => t, StringComparer.Ordinal).ToArray();
        if (preserved.Length == 0) { return; }

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(assemblyName);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        sb.AppendLine("using IntoChat.Contracts;");
        sb.AppendLine("using IntoChat.Invocation;");
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();
        sb.AppendLine("[CompilerGenerated]");
        sb.Append("internal static class AssemblyTypeRegistry_").AppendLine(safeAsm);
        sb.AppendLine("{");
        sb.AppendLine("#pragma warning disable CA2255");
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("#pragma warning restore CA2255");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");
        sb.Append("        AssemblyTypeRegistry.Register(typeof(AssemblyTypeRegistry_").Append(safeAsm).AppendLine(").Assembly, new PreservedType[]");
        sb.AppendLine("        {");
        foreach (var t in preserved)
        {
            sb.Append("            AssemblyTypeRegistry.Preserve<").Append(t).AppendLine(">(),");
        }
        sb.AppendLine("        });");
        if (hasBoxers)
        {
            var allBoxers = preserved
                .Concat(items.SelectMany(static i => i.ExtraBoxers))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static t => t, StringComparer.Ordinal);
            foreach (var t in allBoxers)
            {
                sb.Append("        ReturnTypeBoxers.Register<").Append(t).AppendLine(">();");
            }
        }
        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.AssemblyTypeRegistry.g.cs", sb.ToString());
    }
}
