using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Generators.Neurons;

internal sealed record ContractProxySpec(string ClassName, string ContractTypeDisplay, string Source)
{
    public string ClassName { get; } = ClassName;
    public string ContractTypeDisplay { get; } = ContractTypeDisplay;
    public string Source { get; } = Source;
}

internal static class OsAotProxyEmitter
{
    public static ContractProxySpec? TryBuildProxySpec(INamedTypeSymbol iface, string contractTypeDisplay, IAssemblySymbol currentAssembly)
    {
        if (!TryCollectMethods(iface, currentAssembly, out var methods))
        {
            return null;
        }

        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(currentAssembly.Name);
        var safeName = OsSymbolHelpers.SanitizeIdentifier(contractTypeDisplay);
        var className = "OsAotNeuronProxy_" + safeAsm + "_" + safeName;

        var sb = new StringBuilder();
        sb.Append("internal sealed class ").Append(className)
            .Append(" : global::IntoChat.OS.Invocation.NeuronProxy, ")
            .AppendLine(contractTypeDisplay);
        sb.AppendLine("{");
        for (var i = 0; i < methods.Count; i++)
        {
            AppendMethodMember(sb, methods[i], i);
        }

        sb.AppendLine("}");
        return new ContractProxySpec(className, contractTypeDisplay, sb.ToString());
    }

    public static void AppendProxyClasses(StringBuilder sb, IReadOnlyList<InspectedItem> items)
    {
        foreach (var item in items)
        {
            if (item.Proxy is { } proxy)
            {
                sb.AppendLine("[global::System.Runtime.CompilerServices.CompilerGenerated]");
                sb.AppendLine(proxy.Source);
            }
        }
    }

    public static void AppendProxyRegistrations(StringBuilder sb, IReadOnlyList<InspectedItem> items)
    {
        foreach (var item in items)
        {
            if (item.Proxy is { } proxy)
            {
                sb.Append("        global::IntoChat.OS.Invocation.NeuronProxy.Register<")
                    .Append(proxy.ContractTypeDisplay)
                    .Append(">(static (id, sink) => global::IntoChat.OS.Invocation.NeuronProxy.Initialize<")
                    .Append(proxy.ContractTypeDisplay)
                    .Append(">(new ").Append(proxy.ClassName).AppendLine("(), id, sink));");
            }
        }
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
                if (member.IsStatic)
                {
                    continue;
                }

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

    private static void AppendMethodMember(StringBuilder sb, IMethodSymbol method, int index)
    {
        var declaringDisplay = method.ContainingType.ToDisplayString(OsSymbolHelpers.BareTypeFormat);
        var returnFull = method.ReturnType.ToDisplayString(OsSymbolHelpers.FullFormat);
        var paramTypes = method.Parameters.Length == 0
            ? "global::System.Type.EmptyTypes"
            : "new global::System.Type[] { " + string.Join(", ", method.Parameters.Select(static p => "typeof(" + p.Type.ToDisplayString(OsSymbolHelpers.BareTypeFormat) + ")")) + " }";

        sb.Append("    private static readonly global::System.Reflection.MethodInfo _m").Append(index)
            .Append(" = typeof(").Append(declaringDisplay).Append(").GetMethod(")
            .Append(SymbolDisplay.FormatLiteral(method.Name, quote: true)).Append(", ").Append(paramTypes).AppendLine(")!;");

        var paramDecls = string.Join(", ", method.Parameters.Select(static (p, idx) => p.Type.ToDisplayString(OsSymbolHelpers.FullFormat) + " p" + idx));
        var argValues = method.Parameters.Length == 0
            ? "global::System.Array.Empty<object?>()"
            : "new object?[] { " + string.Join(", ", method.Parameters.Select(static (_, idx) => "(object?)p" + idx)) + " }";

        sb.Append("    ").Append(returnFull).Append(' ').Append(declaringDisplay).Append('.').Append(method.Name)
            .Append('(').Append(paramDecls).AppendLine(")");
        AppendMethodBody(sb, method, index, argValues, returnFull);
    }

    private static void AppendMethodBody(StringBuilder sb, IMethodSymbol method, int index, string argValues, string returnFull)
    {
        var isOneWay = method.GetAttributes().Any(static a =>
            OsSymbolHelpers.FullName(a.AttributeClass) is "IntoChat.OS.Contracts.OneWayCallAttribute" or "IntoChat.OS.OneWayCallAttribute");
        var retNamed = method.ReturnType as INamedTypeSymbol;
        var retOriginal = retNamed is not null ? OsSymbolHelpers.FullName(retNamed.OriginalDefinition) : "";
        if (isOneWay)
        {
            AppendOneWayBody(sb, method.ReturnsVoid, retOriginal, index, argValues);
            return;
        }

        var line = (retOriginal, retNamed) switch
        {
            ("System.Threading.Tasks.Task", _) => $"        => base.CallNone(_m{index}, {argValues});",
            ("System.Threading.Tasks.ValueTask", _) => $"        => new global::System.Threading.Tasks.ValueTask(base.CallNone(_m{index}, {argValues}));",
            ("System.Threading.Tasks.Task`1", { TypeArguments.Length: 1 }) => $"        => base.CallTask<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>(_m{index}, {argValues});",
            ("System.Threading.Tasks.ValueTask`1", { TypeArguments.Length: 1 }) => $"        => base.CallValueTask<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>(_m{index}, {argValues});",
            ("System.Collections.Generic.IAsyncEnumerable`1", { TypeArguments.Length: 1 }) => $"        => base.CallStream<{retNamed.TypeArguments[0].ToDisplayString(OsSymbolHelpers.FullFormat)}>(_m{index}, {argValues});",
            _ when method.ReturnsVoid => $"        => _ = base.Invoke(_m{index}, {argValues});",
            _ => $"        => ({returnFull})base.Invoke(_m{index}, {argValues})!;",
        };
        sb.AppendLine(line);
    }

    private static void AppendOneWayBody(StringBuilder sb, bool returnsVoid, string retOriginal, int index, string argValues)
    {
        if (returnsVoid)
        {
            sb.Append("        => _ = base.CallOneWay(_m").Append(index).Append(", ").Append(argValues).AppendLine(");");
        }
        else if (retOriginal == "System.Threading.Tasks.ValueTask")
        {
            sb.Append("        => new global::System.Threading.Tasks.ValueTask(base.CallOneWay(_m").Append(index).Append(", ").Append(argValues).AppendLine("));");
        }
        else
        {
            sb.Append("        => base.CallOneWay(_m").Append(index).Append(", ").Append(argValues).AppendLine(");");
        }
    }

    private static bool IsSupportedReturnType(ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Void)
        {
            return true;
        }

        if (returnType is not INamedTypeSymbol named)
        {
            return false;
        }

        return OsSymbolHelpers.FullName(named.OriginalDefinition) is "System.Threading.Tasks.Task"
            or "System.Threading.Tasks.Task`1"
            or "System.Threading.Tasks.ValueTask"
            or "System.Threading.Tasks.ValueTask`1"
            or "System.Collections.Generic.IAsyncEnumerable`1";
    }
}
