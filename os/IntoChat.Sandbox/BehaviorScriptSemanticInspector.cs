using System.Collections.Frozen;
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
/// Semantic & syntax inspector for untrusted C# behavior scripts compiled in <c>IntoChat.OS.Sandbox</c>.
/// Rejects unsafe code, I/O, processes, networking, reflection emit, P/Invoke, and Orleans internals,
/// and extracts <c>ScopedContracts</c> (<c>Brain.Get&lt;T&gt;()</c>) and <c>SubscribedSignals</c> (<c>Brain.On&lt;T&gt;()</c>).
/// </summary>
public static class BehaviorScriptSemanticInspector
{
    private static readonly FrozenSet<string> ForbiddenNamespacePrefixes = FrozenSet.ToFrozenSet(
    [
        "System.IO",
        "System.Diagnostics.Process",
        "System.Net.Http",
        "System.Net.Sockets",
        "System.Reflection.Emit",
        "System.Runtime.InteropServices",
        "System.Runtime.Loader",
        "Orleans",
        "Microsoft.Orleans",
        "IntoChat.OS",
        "IntoChat.Kernel",
    ], StringComparer.Ordinal);

    private static readonly FrozenSet<string> ForbiddenTypeNames = FrozenSet.ToFrozenSet(
    [
        "System.Diagnostics.Process",
        "System.Net.Http.HttpClient",
        "System.AppDomain",
        "System.Reflection.Assembly",
        "System.Runtime.CompilerServices.Unsafe",
        "System.Runtime.InteropServices.Marshal",
        "System.Runtime.InteropServices.GCHandle",
        "System.Runtime.InteropServices.NativeLibrary",
        "Orleans.IGrainFactory",
        "Orleans.IGrainWithStringKey",
    ], StringComparer.Ordinal);

    public static BehaviorScriptInspectionResult Inspect(CSharpCompilation compilation)
    {
        var errors = new List<string>();
        var scopedContracts = new HashSet<string>(StringComparer.Ordinal);
        var subscribedSignals = new HashSet<string>(StringComparer.Ordinal);
        var personOnlyCalls = new HashSet<string>(StringComparer.Ordinal);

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
                var ns = usingDirective.Name?.ToString();
                if (!string.IsNullOrWhiteSpace(ns) && IsForbiddenNamespace(ns))
                {
                    errors.Add($"Namespace '{ns}' is forbidden in behavior scripts.");
                }
            }

            foreach (var attr in root.DescendantNodes().OfType<AttributeSyntax>())
            {
                var attrSymbol = model.GetSymbolInfo(attr).Symbol?.ContainingType;
                var fullName = attrSymbol?.ToDisplayString();
                if (fullName is "System.Runtime.InteropServices.DllImportAttribute"
                    or "System.Runtime.InteropServices.LibraryImportAttribute"
                    or "System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute")
                {
                    errors.Add($"Attribute '{fullName}' is forbidden in behavior scripts.");
                }
            }

            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol symbol)
                {
                    continue;
                }

                var containingType = symbol.ContainingType?.ToDisplayString();
                if (containingType is not null && IsForbiddenTypeOrNamespace(containingType))
                {
                    errors.Add($"Invocation on forbidden type '{containingType}.{symbol.Name}' is not permitted.");
                    continue;
                }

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
                var typeSymbol = model.GetTypeInfo(objCreation).Type;
                var fullName = typeSymbol?.ToDisplayString();
                if (fullName is not null && IsForbiddenTypeOrNamespace(fullName))
                {
                    errors.Add($"Instantiation of forbidden type '{fullName}' is not permitted.");
                }
            }
        }

        return new BehaviorScriptInspectionResult(
            Errors: [.. errors.Distinct(StringComparer.Ordinal)],
            ScopedContracts: [.. scopedContracts.OrderBy(static s => s, StringComparer.Ordinal)],
            SubscribedSignals: [.. subscribedSignals.OrderBy(static s => s, StringComparer.Ordinal)],
            PersonOnlyCalls: [.. personOnlyCalls.OrderBy(static s => s, StringComparer.Ordinal)]);
    }

    private static bool IsForbiddenNamespace(string ns)
    {
        foreach (var prefix in ForbiddenNamespacePrefixes)
        {
            if (ns.Equals(prefix, StringComparison.Ordinal)
                || ns.StartsWith(prefix + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsForbiddenTypeOrNamespace(string fullTypeName)
    {
        if (ForbiddenTypeNames.Contains(fullTypeName))
        {
            return true;
        }

        return IsForbiddenNamespace(fullTypeName);
    }
}
