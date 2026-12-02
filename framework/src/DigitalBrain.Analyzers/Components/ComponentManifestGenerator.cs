using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

/// <summary>
/// Generates compile-time <c>[ModuleInitializer]</c> registrations for <c>ComponentRegistry</c>,
/// <c>ComponentManifests</c>, and AOT-friendly <c>ScreenSignals</c> dispatchers without reflection.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComponentManifestGenerator : IIncrementalGenerator
{
    private static readonly SymbolDisplayFormat FullTypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var modelProvider = context.CompilationProvider.Select(static (compilation, ct) => CollectAssemblyModel(compilation, ct));
        context.RegisterSourceOutput(modelProvider, static (spc, model) =>
        {
            if (model is null || (model.Classes.Count == 0 && model.SynapseUnits.Count == 0))
            {
                return;
            }

            spc.AddSource("DigitalBrain.ComponentManifests.g.cs", Emit(model));
        });
    }

    private static AssemblyModel? CollectAssemblyModel(Compilation compilation, System.Threading.CancellationToken ct)
    {
        var manifestsSymbol = compilation.GetTypeByMetadataName("DigitalBrain.Components.ComponentManifests");
        var registrySymbol = compilation.GetTypeByMetadataName("DigitalBrain.Components.ComponentRegistry");
        if (manifestsSymbol is null || registrySymbol is null)
        {
            return null;
        }

        var hasScreenSignals = compilation.GetTypeByMetadataName("DigitalBrain.Kernel.ScreenSignals") is not null;
        var classes = new List<ClassEntry>();
        var synapseByAlias = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var stack = new Stack<INamespaceSymbol>();
        stack.Push(compilation.Assembly.GlobalNamespace);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var ns = stack.Pop();
            foreach (var child in ns.GetNamespaceMembers())
            {
                stack.Push(child);
            }

            foreach (var type in ns.GetTypeMembers())
            {
                VisitType(compilation, type, hasScreenSignals, classes, synapseByAlias, ct);
            }
        }

        classes.Sort(static (a, b) => string.CompareOrdinal(a.TypeDisplay, b.TypeDisplay));
        var units = synapseByAlias
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => new UnitEntry(kv.Key, kv.Value.Distinct(StringComparer.Ordinal).ToList()))
            .ToList();

        var assemblyName = string.IsNullOrWhiteSpace(compilation.Assembly.Name) ? "GeneratedManifests" : compilation.Assembly.Name;
        return new AssemblyModel(assemblyName, classes, units);
    }

    private static void VisitType(
        Compilation compilation,
        INamedTypeSymbol type,
        bool hasScreenSignals,
        List<ClassEntry> classes,
        Dictionary<string, List<string>> synapseByAlias,
        System.Threading.CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (type.TypeKind == TypeKind.Class && type.Arity == 0 && IsAccessibleToAssembly(compilation, type))
        {
            CollectSynapses(type, synapseByAlias);

            if (!type.IsAbstract && !type.IsStatic)
            {
                if (TryBuildModuleEntry(type) is { } moduleEntry)
                {
                    classes.Add(moduleEntry);
                }
                else if (TryBuildNeuronOrScreenEntry(compilation, type, hasScreenSignals) is { } neuronEntry)
                {
                    classes.Add(neuronEntry);
                }
            }
        }

        foreach (var nested in type.GetTypeMembers())
        {
            VisitType(compilation, nested, hasScreenSignals, classes, synapseByAlias, ct);
        }
    }

    private static bool IsAccessibleToAssembly(Compilation compilation, INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                return false;
            }
        }

        return compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);
    }

    private static ClassEntry? TryBuildModuleEntry(INamedTypeSymbol type)
    {
        AttributeData? moduleAttr = null;
        var provides = new List<string>();
        foreach (var attr in type.GetAttributes())
        {
            var full = Rules.FullName(attr.AttributeClass);
            if (full is "DigitalBrain.Modules.ModuleAttribute" or "DigitalBrain.ModuleAttribute")
            {
                moduleAttr = attr;
            }
            else if (full is "DigitalBrain.Modules.ProvidesAttribute" or "DigitalBrain.ProvidesAttribute" && attr.ConstructorArguments.Length == 1)
            {
                var arg = attr.ConstructorArguments[0];
                if (arg.Kind == TypedConstantKind.Array)
                {
                    foreach (var item in arg.Values)
                    {
                        if (item.Value is INamedTypeSymbol provided)
                        {
                            provides.Add(provided.ToDisplayString(FullTypeFormat));
                        }
                    }
                }
            }
        }

        if (moduleAttr is null || moduleAttr.ConstructorArguments.Length == 0 || moduleAttr.ConstructorArguments[0].Value is not string moduleId || string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        return new ClassEntry(
            TypeDisplay: type.ToDisplayString(FullTypeFormat),
            ComponentId: "module." + moduleId,
            KindLiteral: "global::DigitalBrain.Components.ComponentKind.Module",
            Face: null,
            Provides: provides.Distinct(StringComparer.Ordinal).ToList(),
            Reacts: new List<string>(),
            ScreenHandlers: new List<ScreenHandlerSpec>());
    }

    private static ClassEntry? TryBuildNeuronOrScreenEntry(Compilation compilation, INamedTypeSymbol type, bool hasScreenSignals)
    {
        string? neuronType = null;
        AttributeData? screenAttr = null;
        var reacts = new List<string>();

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var attr in current.GetAttributes())
            {
                var attrClass = attr.AttributeClass;
                var full = Rules.FullName(attrClass);
                if (SymbolEqualityComparer.Default.Equals(current, type))
                {
                    if (full is "DigitalBrain.Neurons.NeuronAttribute" or "DigitalBrain.NeuronAttribute"
                        && attr.ConstructorArguments.Length > 0
                        && attr.ConstructorArguments[0].Value is string nType)
                    {
                        neuronType = nType;
                    }
                    else if (attrClass?.Name == "ScreenAttribute")
                    {
                        screenAttr = attr;
                    }
                }

                if (full is "DigitalBrain.Neurons.ReactsAttribute" or "DigitalBrain.ReactsAttribute"
                    && attr.ConstructorArguments.Length >= 2
                    && attr.ConstructorArguments[1].Value is INamedTypeSymbol signalType)
                {
                    reacts.Add(signalType.ToDisplayString(FullTypeFormat));
                }
            }
        }

        var isScreenSubclass = Rules.DerivesFrom(type, "DigitalBrain.Screen");
        if (neuronType is null && screenAttr is not null && screenAttr.ConstructorArguments.Length > 0 && screenAttr.ConstructorArguments[0].Value is string screenAlias)
        {
            neuronType = screenAlias;
        }

        if (string.IsNullOrWhiteSpace(neuronType))
        {
            return null;
        }

        if (screenAttr is null && !isScreenSubclass && reacts.Count == 0)
        {
            return null;
        }

        FaceSpec? face = null;
        if (screenAttr is not null)
        {
            string? title = null;
            string? icon = null;
            string? category = null;
            int? dock = null;
            var maximized = false;
            foreach (var named in screenAttr.NamedArguments)
            {
                switch (named.Key)
                {
                    case "Title":
                        title = named.Value.Value as string;
                        break;
                    case "Icon":
                        icon = named.Value.Value as string;
                        break;
                    case "Category":
                        category = named.Value.Value as string;
                        break;
                    case "Dock":
                        if (named.Value.Value is int d && d >= 0) { dock = d; }
                        break;
                    case "Maximized":
                        if (named.Value.Value is bool m) { maximized = m; }
                        break;
                    case "Launch":
                        if (named.Value.Value is int launchInt && launchInt == 1) { maximized = true; }
                        break;
                }
            }

            face = new FaceSpec(title ?? neuronType!, icon, category, dock, maximized);
        }

        var handlers = hasScreenSignals && (screenAttr is not null || isScreenSubclass)
            ? CollectScreenHandlers(compilation, type)
            : new List<ScreenHandlerSpec>();

        return new ClassEntry(
            TypeDisplay: type.ToDisplayString(FullTypeFormat),
            ComponentId: neuronType!,
            KindLiteral: "global::DigitalBrain.Components.ComponentKind.App",
            Face: face,
            Provides: new List<string>(),
            Reacts: reacts.Distinct(StringComparer.Ordinal).ToList(),
            ScreenHandlers: handlers);
    }

    private static List<ScreenHandlerSpec> CollectScreenHandlers(Compilation compilation, INamedTypeSymbol screenType)
    {
        var handlers = new List<ScreenHandlerSpec>();
        var seenAliases = new HashSet<string>(StringComparer.Ordinal);

        for (var current = screenType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IMethodSymbol method || method.IsStatic || method.MethodKind != MethodKind.Ordinary)
                {
                    continue;
                }

                if (!Rules.Has(method, Rules.OnAttribute) && !Rules.Has(method, "DigitalBrain.OnAttribute"))
                {
                    continue;
                }

                if (!compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
                {
                    continue;
                }

                if (method.Parameters.Length is < 1 or > 2)
                {
                    continue;
                }

                var firstParam = method.Parameters[0].Type as INamedTypeSymbol;
                if (firstParam is null || firstParam.IsAbstract || !Rules.IsOrDerivesFrom(firstParam, Rules.SignalType))
                {
                    continue;
                }

                var takesCt = false;
                if (method.Parameters.Length == 2)
                {
                    if (Rules.FullName(method.Parameters[1].Type as INamedTypeSymbol) != "System.Threading.CancellationToken")
                    {
                        continue;
                    }

                    takesCt = true;
                }

                var returnKind = ClassifyReturnKind(method.ReturnType);
                if (returnKind is null)
                {
                    continue;
                }

                var alias = ResolveSignalAlias(firstParam);
                if (!seenAliases.Add(alias))
                {
                    continue;
                }

                handlers.Add(new ScreenHandlerSpec(
                    Alias: alias,
                    SignalTypeDisplay: firstParam.ToDisplayString(FullTypeFormat),
                    MethodName: method.Name,
                    TakesCancellationToken: takesCt,
                    ReturnKind: returnKind.Value));
            }
        }

        return handlers;
    }

    private static HandlerReturnKind? ClassifyReturnKind(ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Void)
        {
            return HandlerReturnKind.Void;
        }

        var full = Rules.FullName(returnType as INamedTypeSymbol);
        if (full == "System.Threading.Tasks.Task")
        {
            return HandlerReturnKind.Task;
        }

        if (full == "System.Threading.Tasks.ValueTask")
        {
            return HandlerReturnKind.ValueTask;
        }

        return null;
    }

    private static string ResolveSignalAlias(INamedTypeSymbol signalType)
    {
        foreach (var attr in signalType.GetAttributes())
        {
            var full = Rules.FullName(attr.AttributeClass);
            if ((full == "DigitalBrain.SignalAttribute" || full == "DigitalBrain.Contracts.NeuronAliasAttribute")
                && attr.ConstructorArguments.Length > 0
                && attr.ConstructorArguments[0].Value is string alias
                && !string.IsNullOrWhiteSpace(alias))
            {
                return alias;
            }
        }

        return signalType.Name;
    }

    private static void CollectSynapses(INamedTypeSymbol type, Dictionary<string, List<string>> synapseByAlias)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is not IMethodSymbol method || !method.IsStatic)
            {
                continue;
            }

            foreach (var attr in method.GetAttributes())
            {
                if (Rules.FullName(attr.AttributeClass) != Rules.SynapseAttribute || attr.ConstructorArguments.Length == 0)
                {
                    continue;
                }

                var args = attr.ConstructorArguments;
                var hasSignal = args.Length > 1;
                var into = (hasSignal ? args[1] : args[0]).Value as string;
                if (into is null || string.IsNullOrWhiteSpace(into))
                {
                    continue;
                }

                var slash = into.IndexOf('/');
                var stateAlias = slash < 0 ? into : into.Substring(0, slash);
                if (!synapseByAlias.TryGetValue(stateAlias, out var signals))
                {
                    signals = new List<string>();
                    synapseByAlias[stateAlias] = signals;
                }

                if (hasSignal && args[0].Value is INamedTypeSymbol sigType)
                {
                    signals.Add(sigType.ToDisplayString(FullTypeFormat));
                }
            }
        }
    }

    private static string Emit(AssemblyModel model)
    {
        var sanitized = new StringBuilder(model.AssemblyName.Length);
        foreach (var ch in model.AssemblyName)
        {
            sanitized.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.Append("namespace ").Append(model.AssemblyName).AppendLine(";");
        sb.AppendLine();
        sb.Append("internal static class __ComponentManifestInitializer_").AppendLine(sanitized.ToString());
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Initialize()");
        sb.AppendLine("    {");

        foreach (var entry in model.Classes)
        {
            sb.Append("        global::DigitalBrain.Components.ComponentRegistry.Register(typeof(")
                .Append(entry.TypeDisplay)
                .Append("), new global::DigitalBrain.Components.ComponentId(")
                .Append(Quote(entry.ComponentId))
                .AppendLine("));");

            sb.Append("        global::DigitalBrain.Components.ComponentManifests.Register(typeof(")
                .Append(entry.TypeDisplay)
                .Append("), new global::DigitalBrain.Components.ComponentManifest(new global::DigitalBrain.Components.ComponentId(")
                .Append(Quote(entry.ComponentId))
                .Append("), Face: ")
                .Append(FormatFace(entry.Face))
                .Append(", Kind: ")
                .Append(entry.KindLiteral)
                .Append(", Provides: ")
                .Append(FormatTypes(entry.Provides))
                .Append(", Reacts: ")
                .Append(FormatTypes(entry.Reacts))
                .AppendLine("));");

            if (entry.ScreenHandlers.Count > 0)
            {
                sb.Append("        global::DigitalBrain.Kernel.ScreenSignals.Register(typeof(")
                    .Append(entry.TypeDisplay)
                    .AppendLine("), new global::System.Collections.Generic.Dictionary<string, global::DigitalBrain.Kernel.ScreenSignalHandler>(global::System.StringComparer.Ordinal)");
                sb.AppendLine("        {");
                foreach (var handler in entry.ScreenHandlers)
                {
                    sb.Append("            [")
                        .Append(Quote(handler.Alias))
                        .Append("] = new global::DigitalBrain.Kernel.ScreenSignalHandler(typeof(")
                        .Append(handler.SignalTypeDisplay)
                        .Append("), static (target, signal, ct) => ");

                    var callExpr = "((" + entry.TypeDisplay + ")target)." + handler.MethodName + "((" + handler.SignalTypeDisplay + ")signal"
                        + (handler.TakesCancellationToken ? ", ct)" : ")");

                    switch (handler.ReturnKind)
                    {
                        case HandlerReturnKind.Task:
                            sb.Append(callExpr);
                            break;
                        case HandlerReturnKind.ValueTask:
                            sb.Append(callExpr).Append(".AsTask()");
                            break;
                        default:
                            sb.Append("{ ").Append(callExpr).Append("; return global::System.Threading.Tasks.Task.CompletedTask; }");
                            break;
                    }

                    sb.AppendLine("),");
                }

                sb.AppendLine("        });");
            }
        }

        foreach (var unit in model.SynapseUnits)
        {
            sb.Append("        global::DigitalBrain.Components.ComponentManifests.Register(new global::DigitalBrain.Components.ComponentManifest(new global::DigitalBrain.Components.ComponentId(")
                .Append(Quote("unit." + unit.Alias))
                .Append("), Kind: global::DigitalBrain.Components.ComponentKind.Unit, Reacts: ")
                .Append(FormatTypes(unit.Reacts))
                .AppendLine("));");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string FormatFace(FaceSpec? face)
    {
        if (face is null)
        {
            return "null";
        }

        return string.Concat(
            "new global::DigitalBrain.Components.ComponentFace(",
            Quote(face.Title),
            ", Icon: ",
            face.Icon is null ? "null" : Quote(face.Icon),
            ", Category: ",
            face.Category is null ? "null" : Quote(face.Category),
            ", Dock: ",
            face.Dock is null ? "null" : face.Dock.Value.ToString(CultureInfo.InvariantCulture),
            ", Maximized: ",
            face.Maximized ? "true" : "false",
            ")");
    }

    private static string FormatTypes(List<string> types)
    {
        if (types.Count == 0)
        {
            return "null";
        }

        var sb = new StringBuilder("new global::System.Type[] { ");
        for (var i = 0; i < types.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append("typeof(").Append(types[i]).Append(')');
        }

        sb.Append(" }");
        return sb.ToString();
    }

    private static string Quote(string value)
        => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private enum HandlerReturnKind
    {
        Void,
        Task,
        ValueTask,
    }

    private sealed class AssemblyModel(string assemblyName, List<ClassEntry> classes, List<UnitEntry> synapseUnits)
    {
        public string AssemblyName { get; } = assemblyName;
        public List<ClassEntry> Classes { get; } = classes;
        public List<UnitEntry> SynapseUnits { get; } = synapseUnits;
    }

    private sealed class ClassEntry(
        string TypeDisplay,
        string ComponentId,
        string KindLiteral,
        FaceSpec? Face,
        List<string> Provides,
        List<string> Reacts,
        List<ScreenHandlerSpec> ScreenHandlers)
    {
        public string TypeDisplay { get; } = TypeDisplay;
        public string ComponentId { get; } = ComponentId;
        public string KindLiteral { get; } = KindLiteral;
        public FaceSpec? Face { get; } = Face;
        public List<string> Provides { get; } = Provides;
        public List<string> Reacts { get; } = Reacts;
        public List<ScreenHandlerSpec> ScreenHandlers { get; } = ScreenHandlers;
    }

    private sealed class FaceSpec(string title, string? icon, string? category, int? dock, bool maximized)
    {
        public string Title { get; } = title;
        public string? Icon { get; } = icon;
        public string? Category { get; } = category;
        public int? Dock { get; } = dock;
        public bool Maximized { get; } = maximized;
    }

    private sealed class ScreenHandlerSpec(string Alias, string SignalTypeDisplay, string MethodName, bool TakesCancellationToken, HandlerReturnKind ReturnKind)
    {
        public string Alias { get; } = Alias;
        public string SignalTypeDisplay { get; } = SignalTypeDisplay;
        public string MethodName { get; } = MethodName;
        public bool TakesCancellationToken { get; } = TakesCancellationToken;
        public HandlerReturnKind ReturnKind { get; } = ReturnKind;
    }

    private sealed class UnitEntry(string alias, List<string> reacts)
    {
        public string Alias { get; } = alias;
        public List<string> Reacts { get; } = reacts;
    }
}
