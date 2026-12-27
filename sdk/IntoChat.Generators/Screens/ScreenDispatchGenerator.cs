using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Generators.Screens;

[Generator(LanguageNames.CSharp)]
public sealed class ScreenDispatchGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var screens = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        var env = context.CompilationProvider.Select(static (comp, _) =>
            (AssemblyName: comp.AssemblyName ?? "Assembly",
             Enabled: comp.GetTypeByMetadataName("IntoChat.Sdk.UI.Runtime.ScreenSignals") is not null
                || comp.GetTypeByMetadataName("IntoChat.UI.ScreenSignals") is not null));

        context.RegisterSourceOutput(
            screens.Combine(env),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right.AssemblyName, pair.Right.Enabled));
    }

    private static ScreenEntry? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol((ClassDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || symbol.IsAbstract
            || symbol.IsGenericType
            || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)
            || !IsAccessible(symbol)
            || !InheritsScreen(symbol))
        {
            return null;
        }

        var handlers = new List<HandlerEntry>();
        var seenAliases = new HashSet<string>(StringComparer.Ordinal);
        for (var cur = symbol; cur is not null && cur.SpecialType != SpecialType.System_Object; cur = cur.BaseType)
        {
            foreach (var member in cur.GetMembers().OfType<IMethodSymbol>())
            {
                if (member.MethodKind != MethodKind.Ordinary || member.IsStatic) { continue; }
                if (member.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal)) { continue; }
                if (!OsSymbolHelpers.HasAttribute(member, "IntoChat.Neurons.OnAttribute")) { continue; }
                if (member.Parameters.Length is not (1 or 2)) { continue; }
                if (member.Parameters[0].Type is not INamedTypeSymbol sigType || sigType.IsAbstract || !InheritsSignal(sigType)) { continue; }
                if (member.Parameters.Length == 2 && member.Parameters[1].Type.ToDisplayString() != "System.Threading.CancellationToken") { continue; }

                var alias = ResolveSignalAlias(sigType);
                if (!seenAliases.Add(alias)) { continue; }

                var returnKind = member.ReturnsVoid
                    ? ReturnKind.Void
                    : member.ReturnType.ToDisplayString() == "System.Threading.Tasks.ValueTask"
                        ? ReturnKind.ValueTask
                        : ReturnKind.Task;

                handlers.Add(new HandlerEntry(
                    alias,
                    sigType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    member.Name,
                    member.Parameters.Length == 2,
                    returnKind));
            }
        }

        if (handlers.Count == 0) { return null; }

        return new ScreenEntry(
            symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            handlers.ToArray());
    }

    private static string ResolveSignalAlias(INamedTypeSymbol sigType)
    {
        foreach (var attr in sigType.GetAttributes())
        {
            var name = attr.AttributeClass?.ToDisplayString();
            if (name is "DigitalBrain.SignalAttribute" or "IntoChat.SignalAttribute"
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string raw
                && !string.IsNullOrWhiteSpace(raw))
            {
                return raw.Trim();
            }
        }
        return sigType.Name;
    }

    private static bool InheritsScreen(INamedTypeSymbol symbol)
    {
        for (var cur = symbol.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (cur.IsGenericType && cur.OriginalDefinition.ToDisplayString() is "IntoChat.Sdk.UI.Screens.Screen<TState>" or "IntoChat.UI.Screen<TState>") { return true; }
        }
        return false;
    }

    private static bool InheritsSignal(INamedTypeSymbol symbol)
    {
        for (var cur = symbol.BaseType; cur is not null; cur = cur.BaseType)
        {
            if (cur.ToDisplayString() == "DigitalBrain.Signal") { return true; }
        }
        return false;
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

    private static void Emit(SourceProductionContext context, ImmutableArray<ScreenEntry> screens, string assemblyName, bool enabled)
    {
        if (!enabled || screens.IsDefaultOrEmpty) { return; }

        var ordered = screens.OrderBy(static s => s.ScreenDisplay, StringComparer.Ordinal).ToArray();
        var safeAsm = OsSymbolHelpers.SanitizeIdentifier(assemblyName);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Runtime.CompilerServices;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine("using IntoChat.Sdk.UI.Runtime;");
        sb.AppendLine();
        sb.AppendLine("namespace IntoChat.Generated;");
        sb.AppendLine();
        sb.AppendLine("[CompilerGenerated]");
        sb.Append("internal static class ScreenDispatch_").AppendLine(safeAsm);
        sb.AppendLine("{");
        sb.AppendLine("#pragma warning disable CA2255");
        sb.AppendLine("    [ModuleInitializer]");
        sb.AppendLine("#pragma warning restore CA2255");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");

        foreach (var screen in ordered)
        {
            sb.Append("        ScreenSignals.Register(typeof(").Append(screen.ScreenDisplay).AppendLine("), new Dictionary<string, ScreenSignalHandler>(StringComparer.Ordinal)");
            sb.AppendLine("        {");
            foreach (var h in screen.Handlers)
            {
                var aliasLit = SymbolDisplay.FormatLiteral(h.Alias, quote: true);
                var callArgs = h.HasCancellationToken ? $"(({h.SignalDisplay})sig), ct" : $"(({h.SignalDisplay})sig)";
                var body = h.ReturnKind switch
                {
                    ReturnKind.Void => $"{{ (({screen.ScreenDisplay})target).{h.MethodName}({callArgs}); return Task.CompletedTask; }}",
                    ReturnKind.ValueTask => $"(({screen.ScreenDisplay})target).{h.MethodName}({callArgs}).AsTask()",
                    _ => $"(({screen.ScreenDisplay})target).{h.MethodName}({callArgs})",
                };
                sb.Append("            [").Append(aliasLit).Append("] = new ScreenSignalHandler(typeof(").Append(h.SignalDisplay).Append("), static (target, sig, ct) => ").Append(body).AppendLine("),");
            }
            sb.AppendLine("        });");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        context.AddSource("IntoChat.ScreenDispatch.g.cs", sb.ToString());
    }

    private enum ReturnKind { Void, Task, ValueTask }
    private sealed record HandlerEntry(string Alias, string SignalDisplay, string MethodName, bool HasCancellationToken, ReturnKind ReturnKind);
    private sealed record ScreenEntry(string ScreenDisplay, HandlerEntry[] Handlers);
}
