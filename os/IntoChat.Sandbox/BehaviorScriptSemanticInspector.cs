using System.Collections.Frozen;
using IntoChat.Sdk.Sandbox;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Sandbox;

public sealed record BehaviorScriptInspectionResult(
    string[] Errors,
    string[] ScopedContracts,
    string[] SubscribedSignals,
    string[] PersonOnlyCalls);

/// <summary>
/// Semantic &amp; syntax inspector for untrusted C# behavior scripts compiled in <c>IntoChat.OS.Sandbox</c>.
/// Enforces an explicit allowlist of permitted namespaces, types, and members across syntax and semantic nodes,
/// rejects unsafe code, P/Invoke, reflection discovery/invocation, and <see cref="System.Environment"/> access,
/// and extracts <c>ScopedContracts</c> (<c>Brain.Get&lt;T&gt;()</c>) and <c>SubscribedSignals</c> (<c>Brain.On&lt;T&gt;()</c>).
/// </summary>
public static class BehaviorScriptSemanticInspector
{
    private static readonly FrozenSet<string> AllowedNamespaces = FrozenSet.ToFrozenSet(
    [
        "System",
        "System.Text",
        "System.Globalization",
        "System.Threading",
        "System.Diagnostics",
        "System.Runtime.CompilerServices",
        "DigitalBrain",
        "IntoChat",
        "IntoChat.Contracts",
        "Microsoft.Extensions.Logging",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedNamespacePrefixes = FrozenSet.ToFrozenSet(
    [
        "System.Buffers",
        "System.Collections",
        "System.Diagnostics.CodeAnalysis",
        "System.Linq",
        "System.Numerics",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Threading.Tasks",
        "DigitalBrain",
        "IntoChat.Sdk",
        "IntoChat.Contracts",
        "IntoChat.Software",
        "Microsoft.Extensions.Logging",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> DisallowedAdmittedTypes = FrozenSet.ToFrozenSet(
    [
        "Orleans.IGrainFactory",
        "Orleans.IGrainWithStringKey",
    ], StringComparer.Ordinal);

    public static BehaviorScriptInspectionResult Inspect(CSharpCompilation compilation)
    {
        var errors = new List<string>();
        var scopedContracts = new HashSet<string>(StringComparer.Ordinal);
        var subscribedSignals = new HashSet<string>(StringComparer.Ordinal);
        var personOnlyCalls = new HashSet<string>(StringComparer.Ordinal);
        var scriptAssembly = compilation.Assembly;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var root = tree.GetRoot();
            var model = compilation.GetSemanticModel(tree);

            foreach (var unsafeNode in root.DescendantNodes().Where(static n =>
                n is UnsafeStatementSyntax
                or PointerTypeSyntax
                or FixedStatementSyntax
                or SizeOfExpressionSyntax))
            {
                errors.Add($"Unsafe syntax '{unsafeNode.Kind()}' is forbidden in behavior scripts.");
            }

            foreach (var token in root.DescendantTokens().Where(static t => t.IsKind(SyntaxKind.UnsafeKeyword)))
            {
                errors.Add("The 'unsafe' modifier is forbidden in behavior scripts.");
            }

            foreach (var usingDirective in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
            {
                if (usingDirective.Name is null)
                {
                    continue;
                }

                if (usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                {
                    var staticSymbol = model.GetSymbolInfo(usingDirective.Name).Symbol;
                    if (staticSymbol is ITypeSymbol staticType)
                    {
                        ValidateTypeSymbol(staticType, scriptAssembly, errors);
                    }
                    else
                    {
                        errors.Add($"Static using '{usingDirective.Name}' is not permitted in behavior scripts.");
                    }

                    continue;
                }

                var ns = usingDirective.Name.ToString();
                var nsSymbol = model.GetSymbolInfo(usingDirective.Name).Symbol as INamespaceSymbol;
                if (!string.IsNullOrWhiteSpace(ns) && !IsAllowedNamespace(ns, nsSymbol, scriptAssembly))
                {
                    errors.Add($"Namespace '{ns}' is not in the admitted behavior script allowlist.");
                }
            }

            foreach (var attr in root.DescendantNodes().OfType<AttributeSyntax>())
            {
                var attrSymbol = model.GetSymbolInfo(attr).Symbol;
                if (attrSymbol is IMethodSymbol attrCtor)
                {
                    ValidateMemberSymbol(attrCtor, scriptAssembly, errors);
                }
                else
                {
                    var attrType = model.GetTypeInfo(attr).Type;
                    ValidateTypeSymbol(attrType, scriptAssembly, errors);
                }
            }

            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol symbol)
                {
                    continue;
                }

                ValidateMemberSymbol(symbol, scriptAssembly, errors);

                // Extract ScopedContracts from Brain.Get<T>() and SubscribedSignals from Brain.On<T>()
                if (symbol.TypeArguments.Length == 1)
                {
                    var argType = symbol.TypeArguments[0].ToDisplayString();
                    if (string.Equals(symbol.Name, "Get", StringComparison.Ordinal))
                    {
                        scopedContracts.Add(argType);
                    }
                    else if (string.Equals(symbol.Name, "On", StringComparison.Ordinal))
                    {
                        subscribedSignals.Add(argType);
                    }
                }
            }

            foreach (var objCreation in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
            {
                var ctorSymbol = model.GetSymbolInfo(objCreation).Symbol as IMethodSymbol;
                if (ctorSymbol is not null)
                {
                    ValidateMemberSymbol(ctorSymbol, scriptAssembly, errors);
                }
                else
                {
                    ValidateTypeSymbol(model.GetTypeInfo(objCreation).Type, scriptAssembly, errors);
                }
            }

            foreach (var memberAccess in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                var symbol = model.GetSymbolInfo(memberAccess).Symbol;
                ValidateResolvedSymbol(symbol, scriptAssembly, errors);
                ValidateTypeSymbol(model.GetTypeInfo(memberAccess).Type, scriptAssembly, errors);
            }

            foreach (var identifier in root.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (identifier.Ancestors().OfType<UsingDirectiveSyntax>().Any())
                {
                    continue;
                }

                if (identifier.IsVar)
                {
                    ValidateTypeSymbol(model.GetTypeInfo(identifier).Type, scriptAssembly, errors);
                    continue;
                }

                var symbol = model.GetSymbolInfo(identifier).Symbol;
                ValidateResolvedSymbol(symbol, scriptAssembly, errors);
            }

            foreach (var genericName in root.DescendantNodes().OfType<GenericNameSyntax>())
            {
                if (genericName.Ancestors().OfType<UsingDirectiveSyntax>().Any())
                {
                    continue;
                }

                var symbol = model.GetSymbolInfo(genericName).Symbol;
                ValidateResolvedSymbol(symbol, scriptAssembly, errors);
                ValidateTypeSymbol(model.GetTypeInfo(genericName).Type, scriptAssembly, errors);
            }

            foreach (var typeOfExpr in root.DescendantNodes().OfType<TypeOfExpressionSyntax>())
            {
                ValidateTypeSymbol(model.GetTypeInfo(typeOfExpr.Type).Type, scriptAssembly, errors);
            }
        }

        return new BehaviorScriptInspectionResult(
            Errors: [.. errors.Distinct(StringComparer.Ordinal)],
            ScopedContracts: [.. scopedContracts.OrderBy(static s => s, StringComparer.Ordinal)],
            SubscribedSignals: [.. subscribedSignals.OrderBy(static s => s, StringComparer.Ordinal)],
            PersonOnlyCalls: [.. personOnlyCalls.OrderBy(static s => s, StringComparer.Ordinal)]);
    }

    private static bool IsAllowedNamespace(string ns, INamespaceSymbol? nsSymbol, IAssemblySymbol scriptAssembly)
    {
        if (AllowedNamespaces.Contains(ns))
        {
            return true;
        }

        foreach (var prefix in AllowedNamespacePrefixes)
        {
            if (ns.Equals(prefix, StringComparison.Ordinal)
                || ns.StartsWith(prefix + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (nsSymbol is not null)
        {
            foreach (var constituent in nsSymbol.ConstituentNamespaces)
            {
                var asm = constituent.ContainingAssembly;
                if (asm is null)
                {
                    continue;
                }

                if (SymbolEqualityComparer.Default.Equals(asm, scriptAssembly))
                {
                    return true;
                }

                if (PeAssemblyVerifier.IsTrustedAdmittedContractAssembly(asm.Name, AppContext.BaseDirectory))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void ValidateResolvedSymbol(ISymbol? symbol, IAssemblySymbol scriptAssembly, List<string> errors)
    {
        switch (symbol)
        {
            case null:
            case INamespaceSymbol:
            case ILocalSymbol:
            case IParameterSymbol:
            case IRangeVariableSymbol:
            case ILabelSymbol:
            case ITypeParameterSymbol:
                return;
            case ITypeSymbol typeSymbol:
                ValidateTypeSymbol(typeSymbol, scriptAssembly, errors);
                return;
            case IMethodSymbol:
            case IPropertySymbol:
            case IFieldSymbol:
            case IEventSymbol:
                ValidateMemberSymbol(symbol, scriptAssembly, errors);
                return;
        }
    }

    private static void ValidateMemberSymbol(ISymbol member, IAssemblySymbol scriptAssembly, List<string> errors)
    {
        var containingType = member.ContainingType;
        if (containingType is not null)
        {
            ValidateTypeSymbol(containingType, scriptAssembly, errors);

            if (!SymbolEqualityComparer.Default.Equals(containingType.ContainingAssembly, scriptAssembly))
            {
                var asmName = containingType.ContainingAssembly?.Name;
                var fullTypeName = GetMetadataFullName(containingType.OriginalDefinition);
                if (PeAssemblyVerifier.IsCoreBclAssembly(asmName)
                    && !PeAssemblyVerifier.IsCoreBclMemberAllowed(fullTypeName, member.Name))
                {
                    errors.Add($"Member '{fullTypeName}.{member.Name}' is not permitted in behavior scripts.");
                }
            }
        }

        switch (member)
        {
            case IMethodSymbol method:
                foreach (var typeArg in method.TypeArguments)
                {
                    ValidateTypeSymbol(typeArg, scriptAssembly, errors);
                }

                ValidateTypeSymbol(method.ReturnType, scriptAssembly, errors);
                break;
            case IPropertySymbol property:
                ValidateTypeSymbol(property.Type, scriptAssembly, errors);
                break;
            case IFieldSymbol field:
                ValidateTypeSymbol(field.Type, scriptAssembly, errors);
                break;
            case IEventSymbol ev:
                ValidateTypeSymbol(ev.Type, scriptAssembly, errors);
                break;
        }
    }

    private static void ValidateTypeSymbol(ITypeSymbol? type, IAssemblySymbol scriptAssembly, List<string> errors)
    {
        if (type is null or IErrorTypeSymbol or ITypeParameterSymbol)
        {
            return;
        }

        if (type is IArrayTypeSymbol arrayType)
        {
            ValidateTypeSymbol(arrayType.ElementType, scriptAssembly, errors);
            return;
        }

        if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
        {
            errors.Add($"Pointer type '{type.ToDisplayString()}' is forbidden in behavior scripts.");
            return;
        }

        if (type is IDynamicTypeSymbol)
        {
            errors.Add("The 'dynamic' type is forbidden in behavior scripts.");
            return;
        }

        if (type is not INamedTypeSymbol named)
        {
            return;
        }

        foreach (var typeArg in named.TypeArguments)
        {
            ValidateTypeSymbol(typeArg, scriptAssembly, errors);
        }

        var original = named.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(original.ContainingAssembly, scriptAssembly))
        {
            return;
        }

        var fullName = GetMetadataFullName(original);
        if (PeAssemblyVerifier.IsExplicitlyForbiddenType(fullName) || DisallowedAdmittedTypes.Contains(fullName))
        {
            errors.Add($"Type '{fullName}' is forbidden in behavior scripts.");
            return;
        }

        var asmName = original.ContainingAssembly?.Name;
        if (string.IsNullOrWhiteSpace(asmName) || !PeAssemblyVerifier.IsAssemblyAllowed(asmName))
        {
            errors.Add($"Type '{fullName}' from assembly '{asmName ?? "<unknown>"}' is not permitted in behavior scripts.");
            return;
        }

        if (PeAssemblyVerifier.IsCoreBclAssembly(asmName) && !PeAssemblyVerifier.IsCoreBclTypeAllowed(fullName))
        {
            errors.Add($"Type '{fullName}' is not in the admitted core BCL allowlist.");
        }
    }

    private static string GetMetadataFullName(INamedTypeSymbol type)
    {
        var parts = new Stack<string>();
        INamedTypeSymbol? current = type;
        while (current is not null)
        {
            parts.Push(current.MetadataName);
            current = current.ContainingType;
        }

        var ns = type.ContainingNamespace;
        var nsName = ns is null || ns.IsGlobalNamespace ? string.Empty : ns.ToDisplayString();
        var nested = string.Join('+', parts);
        return string.IsNullOrEmpty(nsName) ? nested : $"{nsName}.{nested}";
    }
}
