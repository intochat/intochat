using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Neurons;

[Generator(LanguageNames.CSharp)]
public sealed class NeuronContractGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var contracts = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is InterfaceDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        var flags = context.CompilationProvider.Select(static (comp, _) => BuildFlags(comp));

        context.RegisterSourceOutput(
            contracts.Combine(flags),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right));
    }

    private static GeneratorFlags BuildFlags(Compilation compilation)
    {
        var hasCatalog = compilation.GetTypeByMetadataName("IntoChat.Contracts.ContractCatalog") is not null
            && !string.Equals(compilation.AssemblyName, "IntoChat.Generators", StringComparison.Ordinal);
        var decl = compilation.GetTypeByMetadataName("IntoChat.Invocation.NeuronProxy");
        var init = decl?.GetMembers("Initialize").OfType<IMethodSymbol>().FirstOrDefault();
        var hasProxy = init is not null && compilation.IsSymbolAccessibleWithin(init, compilation.Assembly);
        var dispatchDecl = compilation.GetTypeByMetadataName("IntoChat.Contracts.ContractProxyDispatch");
        var hasDispatch = dispatchDecl is not null
            && compilation.IsSymbolAccessibleWithin(dispatchDecl, compilation.Assembly)
            && !string.Equals(compilation.AssemblyName, "IntoChat.Generators", StringComparison.Ordinal);
        return new GeneratorFlags(hasCatalog, hasProxy, hasDispatch, compilation.AssemblyName ?? "");
    }

    private static ContractEntry? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol((InterfaceDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || symbol.IsGenericType
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
            || !IsAccessible(symbol))
        {
            return null;
        }

        var isDiscoverable = IsDiscoverableContract(symbol);
        var isPublic = symbol.DeclaredAccessibility == Accessibility.Public;
        var ns = symbol.ContainingNamespace?.IsGlobalNamespace == true ? null : symbol.ContainingNamespace?.ToDisplayString();
        var isAuthority = isPublic && IsAuthority(symbol, ns);
        if (!isDiscoverable && !isAuthority)
        {
            return null;
        }

        var display = symbol.ToDisplayString(OsSymbolHelpers.BareTypeFormat);
        var proxy = isDiscoverable ? NeuronProxyEmitter.TryBuildProxySpec(symbol, display, compilation.Assembly) : null;
        if (!isPublic)
        {
            return proxy is null ? null : new ContractEntry(null, display, display, null, null, null, false, [], [], proxy);
        }

        var fullName = ns is null ? symbol.Name : $"{ns}.{symbol.Name}";
        var defaultType = GetAttributeStringArg(symbol, "IntoChat.Contracts.DefaultNeuronTypeAttribute");
        var explicitAlias = GetAttributeStringArg(symbol, "IntoChat.Contracts.NeuronAliasAttribute");
        var derived = DeriveAlias(symbol.Name);
        var canonical = !string.IsNullOrWhiteSpace(explicitAlias)
            ? explicitAlias!.Trim().ToLowerInvariant()
            : !string.IsNullOrWhiteSpace(defaultType)
                ? defaultType!.Trim().ToLowerInvariant()
                : derived;

        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { canonical, fullName, symbol.Name, derived };
        if (!string.IsNullOrWhiteSpace(defaultType)) { aliases.Add(defaultType!.Trim()); }
        foreach (var a in GetNeuronAliasStrings(symbol)) { aliases.Add(a); }

        var ifacePersonOnly = GetPersonOnlyReason(symbol);
        var methods = new List<MethodEntry>();
        foreach (var member in symbol.GetMembers().OfType<IMethodSymbol>().Where(static m => m.MethodKind == MethodKind.Ordinary))
        {
            if (IsRestrictedMethod(member)) { continue; }
            var methodPersonOnly = GetPersonOnlyReason(member);
            var requiresApproval = ifacePersonOnly.HasValue || methodPersonOnly.HasValue || UsesConfirmationTypes(member);
            var reason = requiresApproval
                ? (!string.IsNullOrWhiteSpace(methodPersonOnly.Reason)
                    ? methodPersonOnly.Reason
                    : !string.IsNullOrWhiteSpace(ifacePersonOnly.Reason)
                        ? ifacePersonOnly.Reason
                        : $"Calling {symbol.Name}.{member.Name} requires Person approval.")
                : null;
            var parms = string.Join(", ", member.Parameters.Select(static p => $"{p.Type.Name} {p.Name}"));
            methods.Add(new MethodEntry(member.Name, $"{member.ReturnType.Name} {member.Name}({parms})", requiresApproval, reason));
        }

        return new ContractEntry(
            canonical,
            fullName,
            display,
            symbol.Name,
            ns,
            defaultType,
            isAuthority,
            aliases.OrderBy(static s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            methods.OrderBy(static m => m.Name, StringComparer.Ordinal).ToArray(),
            proxy);
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<ContractEntry> entries, GeneratorFlags flags)
    {
        if (entries.IsDefaultOrEmpty || (!flags.HasCatalog && !flags.HasProxy && !flags.HasDispatch))
        {
            return;
        }

        var catalogEntries = flags.HasCatalog
            ? entries.Where(static e => e.Alias is not null).OrderBy(static e => e.FullName, StringComparer.Ordinal).ToArray()
            : Array.Empty<ContractEntry>();
        var proxyEntries = flags.HasProxy
            ? entries.Where(static e => e.Proxy is not null).OrderBy(static e => e.FullName, StringComparer.Ordinal).ToArray()
            : Array.Empty<ContractEntry>();
        var dispatchTypes = flags.HasDispatch
            ? entries.Select(static e => e.Display).Distinct(StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        if (catalogEntries.Length == 0 && proxyEntries.Length == 0 && dispatchTypes.Length == 0)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        if (proxyEntries.Length > 0)
        {
            sb.AppendLine("using System.Text.Json;");
            sb.AppendLine("using System.Threading;");
            sb.AppendLine("using System.Threading.Tasks;");
            sb.AppendLine("using IntoChat.Invocation;");
        }
        if (catalogEntries.Length > 0 || dispatchTypes.Length > 0) { sb.AppendLine("using IntoChat.Contracts;"); }
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();

        foreach (var e in proxyEntries)
        {
            sb.AppendLine("[CompilerGenerated]");
            sb.AppendLine(e.Proxy!.Source);
        }

        var registrarName = "NeuronContracts_" + OsSymbolHelpers.SanitizeIdentifier(flags.AssemblyName);
        sb.AppendLine("[CompilerGenerated]");
        sb.Append("internal static class ").AppendLine(registrarName);
        sb.AppendLine("{");
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");
        if (catalogEntries.Length > 0) { AppendCatalogRegistration(sb, catalogEntries); }
        foreach (var e in proxyEntries)
        {
            var p = e.Proxy!;
            sb.Append("        NeuronProxy.Register<")
                .Append(p.ContractTypeDisplay)
                .Append(">(static (id, sink) => NeuronProxy.Initialize<")
                .Append(p.ContractTypeDisplay)
                .Append(">(new ").Append(p.ClassName).AppendLine("(), id, sink));");
        }
        foreach (var display in dispatchTypes)
        {
            sb.Append("        ContractProxyDispatch.Register<")
                .Append(display)
                .AppendLine(">();");
        }
        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.NeuronContracts.g.cs", sb.ToString());
    }

    private static void AppendCatalogRegistration(StringBuilder sb, ContractEntry[] entries)
    {
        sb.AppendLine("        ContractCatalog.Register(");
        for (var i = 0; i < entries.Length; i++)
        {
            var e = entries[i];
            var comma = i < entries.Length - 1 ? "," : "";
            sb.Append("            new ContractDescriptor(")
                .Append(Lit(e.Alias)).Append(", ")
                .Append(Lit(e.FullName)).Append(", ")
                .Append(Lit(e.ShortName)).Append(", ")
                .Append(Lit(e.Namespace)).Append(", ")
                .Append(Lit(e.DefaultNeuronType)).Append(", ")
                .Append(e.IsAuthority ? "true" : "false").Append(", ")
                .Append("new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ")
                .Append(string.Join(", ", e.Aliases.Select(Lit)))
                .Append(" }, new ContractMethod[] { ")
                .Append(string.Join(", ", e.Methods.Select(static m =>
                    $"new ContractMethod({Lit(m.Name)}, {Lit(m.Signature)}, {(m.RequiresPersonApproval ? "true" : "false")}, {Lit(m.ApprovalReason)})")))
                .Append(" })").AppendLine(comma);
        }
        sb.AppendLine("        );");
    }

    private static bool IsAccessible(INamedTypeSymbol symbol)
    {
        for (var cur = symbol; cur is not null; cur = cur.ContainingType)
        {
            if ((cur.DeclaredAccessibility != Accessibility.Public && cur.DeclaredAccessibility != Accessibility.Internal) || cur.IsGenericType)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAuthority(INamedTypeSymbol symbol, string? ns)
    {
        if (string.Equals(ns, "IntoChat.Confirmation", StringComparison.Ordinal)
            || string.Equals(ns, "IntoChat.Sdk.Tools.Confirmation", StringComparison.Ordinal)) { return true; }
        if (HasRestrictedAccess(symbol)) { return true; }
        var methods = symbol.GetMembers().OfType<IMethodSymbol>().Where(static m => m.MethodKind == MethodKind.Ordinary).ToArray();
        return methods.Length > 0 && methods.All(static m => HasExplicitNonPublicAccess(m));
    }

    private static bool IsDiscoverableContract(INamedTypeSymbol symbol)
        => OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.NeuronAliasAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.DefaultNeuronTypeAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.DefaultNeuronKeyAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.ConnectionContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.Contracts.EntityContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.CapabilityAttribute");

    private static bool HasRestrictedAccess(ISymbol symbol)
        => symbol.GetAttributes().Any(static attr =>
            attr.AttributeClass?.ToDisplayString() == "IntoChat.Access.PersonOnlyAttribute"
            || (IsAccessAttribute(attr.AttributeClass) && attr.AttributeClass?.ToDisplayString() is not ("IntoChat.Access.PublicAttribute" or "IntoChat.Access.SharedAttribute")));

    private static bool HasExplicitNonPublicAccess(IMethodSymbol method)
        => method.GetAttributes().Any(static a => IsAccessAttribute(a.AttributeClass) && a.AttributeClass?.ToDisplayString() != "IntoChat.Access.PublicAttribute");

    private static bool IsRestrictedMethod(IMethodSymbol method)
        => method.GetAttributes().Any(static a => IsAccessAttribute(a.AttributeClass) && a.AttributeClass?.ToDisplayString() is not ("IntoChat.Access.PublicAttribute" or "IntoChat.Access.SharedAttribute"));

    private static bool IsAccessAttribute(INamedTypeSymbol? attrClass)
    {
        for (var cur = attrClass; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == "IntoChat.Access.AccessAttribute") { return true; }
        }
        return false;
    }

    private static (bool HasValue, string? Reason) GetPersonOnlyReason(ISymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() == "IntoChat.Access.PersonOnlyAttribute")
            {
                return (true, attr.ConstructorArguments.Length > 0 ? attr.ConstructorArguments[0].Value as string : null);
            }
        }
        return (false, null);
    }

    private static bool UsesConfirmationTypes(IMethodSymbol method)
        => IsConfirmationType(method.ReturnType) || method.Parameters.Any(static p => IsConfirmationType(p.Type));

    private static bool IsConfirmationType(ITypeSymbol type)
        => type.ToDisplayString() is "IntoChat.Confirmation.ConfirmationRequest" or "IntoChat.Confirmation.ConfirmationAnswer"
            or "IntoChat.Sdk.Tools.Confirmation.ConfirmationRequest" or "IntoChat.Sdk.Tools.Confirmation.ConfirmationAnswer"
            || (type is INamedTypeSymbol named && named.IsGenericType && named.TypeArguments.Any(IsConfirmationType));

    private static string? GetAttributeStringArg(INamedTypeSymbol symbol, string attrName)
        => symbol.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == attrName && a.ConstructorArguments.Length > 0)?
            .ConstructorArguments[0].Value as string;

    private static IEnumerable<string> GetNeuronAliasStrings(INamedTypeSymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes().Where(static a => a.AttributeClass?.ToDisplayString() == "IntoChat.Contracts.NeuronAliasAttribute"))
        {
            if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string alias && !string.IsNullOrWhiteSpace(alias))
            {
                yield return alias.Trim();
            }
            if (attr.ConstructorArguments.Length > 1 && attr.ConstructorArguments[1].Kind == TypedConstantKind.Array)
            {
                foreach (var item in attr.ConstructorArguments[1].Values)
                {
                    if (item.Value is string former && !string.IsNullOrWhiteSpace(former)) { yield return former.Trim(); }
                }
            }
        }
    }

    private static string DeriveAlias(string name)
        => (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name.Substring(1) : name).ToLowerInvariant();

    private static string Lit(string? value)
        => value is null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private sealed record GeneratorFlags(bool HasCatalog, bool HasProxy, bool HasDispatch, string AssemblyName);
    private sealed record MethodEntry(string Name, string Signature, bool RequiresPersonApproval, string? ApprovalReason);
    private sealed record ContractEntry(
        string? Alias,
        string FullName,
        string Display,
        string? ShortName,
        string? Namespace,
        string? DefaultNeuronType,
        bool IsAuthority,
        string[] Aliases,
        MethodEntry[] Methods,
        ContractProxySpec? Proxy);
}
