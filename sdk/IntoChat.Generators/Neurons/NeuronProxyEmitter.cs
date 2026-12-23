using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.Generators.Neurons;

internal sealed record ContractProxySpec(string ClassName, string ContractTypeDisplay, string Source);

internal static class NeuronProxyEmitter
{
    public static ContractProxySpec? TryBuildProxySpec(INamedTypeSymbol iface, string contractTypeDisplay, IAssemblySymbol currentAssembly)
    {
        if (!TryCollectMethods(iface, currentAssembly, out var methods))
        {
            return null;
        }

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(currentAssembly.Name);
        var safeName = OsSymbolHelpers.SanitizeIdentifier(contractTypeDisplay);
        var className = "NeuronProxy_" + safeAsm + "_" + safeName;

        var sb = new StringBuilder();
        sb.Append("internal sealed class ").Append(className)
            .Append(" : global::IntoChat.Invocation.NeuronProxy, ")
            .AppendLine(contractTypeDisplay);
        sb.AppendLine("{");
        foreach (var method in methods)
        {
            AppendMethodMember(sb, method);
        }

        sb.AppendLine("}");
        return new ContractProxySpec(className, contractTypeDisplay, sb.ToString());
    }

    private static bool TryCollectMethods(INamedTypeSymbol iface, IAssemblySymbol currentAssembly, out List<IMethodSymbol> methods)
    {
        methods = new List<IMethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var current in iface.AllInterfaces.Add(iface))
        {
            if (!IsSupportedContractInterface(current, currentAssembly))
            {
                return false;
            }

            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic) { continue; }
                if (member is IPropertySymbol or IEventSymbol || (member is IMethodSymbol m && !TryAddMethod(m, methods, seen)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsSupportedContractInterface(INamedTypeSymbol current, IAssemblySymbol currentAssembly)
    {
        if (OsSymbolHelpers.FullName(current) is "System.IDisposable" or "System.IAsyncDisposable")
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(current.ContainingAssembly, currentAssembly))
        {
            return true;
        }

        var name = current.ContainingAssembly.Name;
        return name.StartsWith("System", StringComparison.Ordinal)
            || name.StartsWith("DigitalBrain", StringComparison.Ordinal)
            || name.StartsWith("IntoChat", StringComparison.Ordinal)
            || name.EndsWith(".Contracts", StringComparison.Ordinal);
    }

    private static bool TryAddMethod(IMethodSymbol method, List<IMethodSymbol> methods, HashSet<string> seen)
    {
        if (method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod)
        {
            return false;
        }

        if (method.Parameters.Any(static p => p.RefKind != RefKind.None) || !IsSupportedReturnType(method.ReturnType))
        {
            return false;
        }

        var sig = method.Name + "(" + string.Join(",", method.Parameters.Select(static p => p.Type.ToDisplayString(OsSymbolHelpers.BareTypeFormat))) + ")";
        if (seen.Add(sig))
        {
            methods.Add(method);
        }

        return true;
    }

    private static void AppendMethodMember(StringBuilder sb, IMethodSymbol method)
    {
        var declaringDisplay = method.ContainingType.ToDisplayString(OsSymbolHelpers.BareTypeFormat);
        var returnFull = method.ReturnType.ToDisplayString(OsSymbolHelpers.FullFormat);
        var paramDecls = string.Join(", ", method.Parameters.Select(static (p, idx) => p.Type.ToDisplayString(OsSymbolHelpers.FullFormat) + " p" + idx));

        var ctExpr = "global::System.Threading.CancellationToken.None";
        var encodedArgs = new List<string>();
        for (var idx = 0; idx < method.Parameters.Length; idx++)
        {
            var p = method.Parameters[idx];
            if (OsSymbolHelpers.FullName(p.Type as INamedTypeSymbol) == "System.Threading.CancellationToken")
            {
                ctExpr = "p" + idx;
                continue;
            }

            encodedArgs.Add($"global::IntoChat.Invocation.RuntimeProtocol.SerializeToElement(p{idx}, typeof({p.Type.ToDisplayString(OsSymbolHelpers.BareTypeFormat)}))");
        }

        var argsExpr = encodedArgs.Count == 0
            ? "global::System.Array.Empty<global::System.Text.Json.JsonElement>()"
            : "new global::System.Text.Json.JsonElement[] { " + string.Join(", ", encodedArgs) + " }";
        var methodLit = SymbolDisplay.FormatLiteral(method.Name, quote: true);
        var interleaved = IsInterleaved(method) ? "true" : "false";
        var timeoutMs = GetTimeoutMs(method);

        sb.Append("    ").Append(returnFull).Append(' ').Append(declaringDisplay).Append('.').Append(method.Name)
            .Append('(').Append(paramDecls).AppendLine(")");
        AppendMethodBody(sb, method, methodLit, argsExpr, interleaved, timeoutMs, ctExpr);
    }

    private static void AppendMethodBody(StringBuilder sb, IMethodSymbol method, string methodLit, string argsExpr, string interleaved, int timeoutMs, string ctExpr)
    {
        var isOneWay = method.GetAttributes().Any(static a =>
            OsSymbolHelpers.FullName(a.AttributeClass) is "Orleans.Concurrency.OneWayAttribute");
        var retNamed = method.ReturnType as INamedTypeSymbol;
        var retOriginal = retNamed is not null ? OsSymbolHelpers.FullName(retNamed.OriginalDefinition) : "";
        if (isOneWay)
        {
            if (method.ReturnsVoid) { sb.AppendLine($"        => _ = base.CallOneWay({methodLit}, {argsExpr}, {interleaved});"); }
            else if (retOriginal == "System.Threading.Tasks.ValueTask") { sb.AppendLine($"        => new global::System.Threading.Tasks.ValueTask(base.CallOneWay({methodLit}, {argsExpr}, {interleaved}));"); }
            else { sb.AppendLine($"        => base.CallOneWay({methodLit}, {argsExpr}, {interleaved});"); }
            return;
        }

        var line = (retOriginal, retNamed) switch
        {
            ("System.Threading.Tasks.Task", _) => $"        => base.CallNone({methodLit}, {argsExpr}, {interleaved}, {timeoutMs}, {ctExpr});",
            ("System.Threading.Tasks.ValueTask", _) => $"        => new global::System.Threading.Tasks.ValueTask(base.CallNone({methodLit}, {argsExpr}, {interleaved}, {timeoutMs}, {ctExpr}));",
            ("System.Threading.Tasks.Task`1", { TypeArguments.Length: 1 }) => $"        => base.CallTask<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>({methodLit}, {argsExpr}, {interleaved}, {timeoutMs}, {ctExpr});",
            ("System.Threading.Tasks.ValueTask`1", { TypeArguments.Length: 1 }) => $"        => base.CallValueTask<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>({methodLit}, {argsExpr}, {interleaved}, {timeoutMs}, {ctExpr});",
            ("System.Collections.Generic.IAsyncEnumerable`1", { TypeArguments.Length: 1 }) => $"        => base.CallStream<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>({methodLit}, {argsExpr}, {interleaved}, {ctExpr});",
            _ => $"        => _ = base.CallOneWay({methodLit}, {argsExpr}, {interleaved});",
        };
        sb.AppendLine(line);
    }

    private static bool IsInterleaved(IMethodSymbol method)
        => method.GetAttributes().Any(static a =>
            OsSymbolHelpers.FullName(a.AttributeClass) is "Orleans.Concurrency.ReadOnlyAttribute" or "Orleans.Concurrency.AlwaysInterleaveAttribute");

    private static int GetTimeoutMs(IMethodSymbol method)
    {
        foreach (var attr in method.GetAttributes())
        {
            if (OsSymbolHelpers.FullName(attr.AttributeClass) is "Orleans.ResponseTimeoutAttribute"
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string raw
                && TimeSpan.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                && parsed > TimeSpan.Zero)
            {
                return (int)parsed.TotalMilliseconds;
            }
        }
        return 0;
    }

    private static bool IsSupportedReturnType(ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Void) { return true; }
        if (returnType is not INamedTypeSymbol named) { return false; }
        return OsSymbolHelpers.FullName(named.OriginalDefinition) is "System.Threading.Tasks.Task"
            or "System.Threading.Tasks.Task`1"
            or "System.Threading.Tasks.ValueTask"
            or "System.Threading.Tasks.ValueTask`1"
            or "System.Collections.Generic.IAsyncEnumerable`1";
    }
}
