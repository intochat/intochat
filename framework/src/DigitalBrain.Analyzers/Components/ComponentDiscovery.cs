using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

internal static class ComponentDiscovery
{
    private static readonly SymbolDisplayFormat FullTypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers | SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    public static AssemblyCatalog? Collect(Compilation compilation, CancellationToken ct)
    {
        if (compilation.GetTypeByMetadataName("DigitalBrain.Components.ComponentCatalog") is null)
        {
            return null;
        }

        var hasScreenSignals = compilation.GetTypeByMetadataName("DigitalBrain.Kernel.ScreenSignals") is not null;
        var modules = new List<ModuleSpec>();
        var apps = new List<AppSpec>();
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
                VisitType(compilation, type, hasScreenSignals, modules, apps, synapseByAlias, ct);
            }
        }

        modules.Sort(static (a, b) => string.CompareOrdinal(a.TypeDisplay, b.TypeDisplay));
        apps.Sort(static (a, b) => string.CompareOrdinal(a.TypeDisplay, b.TypeDisplay));
        var units = synapseByAlias
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => new UnitSpec(kv.Key, kv.Value.Distinct(StringComparer.Ordinal).ToList()))
            .ToList();

        var assemblyName = string.IsNullOrWhiteSpace(compilation.Assembly.Name)
            ? "GeneratedManifests"
            : compilation.Assembly.Name;

        return new AssemblyCatalog(assemblyName, modules, apps, units);
    }

    private static void VisitType(
        Compilation compilation,
        INamedTypeSymbol type,
        bool hasScreenSignals,
        List<ModuleSpec> modules,
        List<AppSpec> apps,
        Dictionary<string, List<string>> synapseByAlias,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (type.TypeKind == TypeKind.Class && type.Arity == 0 && IsAccessibleToAssembly(compilation, type))
        {
            CollectSynapses(type, synapseByAlias);

            if (!type.IsAbstract && !type.IsStatic)
            {
                if (TryBuildModule(type) is { } moduleSpec)
                {
                    modules.Add(moduleSpec);
                }
                else if (TryBuildApp(compilation, type, hasScreenSignals) is { } appSpec)
                {
                    apps.Add(appSpec);
                }
            }
        }

        foreach (var nested in type.GetTypeMembers())
        {
            VisitType(compilation, nested, hasScreenSignals, modules, apps, synapseByAlias, ct);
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

    private static ModuleSpec? TryBuildModule(INamedTypeSymbol type)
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

        return new ModuleSpec(
            type.ToDisplayString(FullTypeFormat),
            moduleId,
            provides.Distinct(StringComparer.Ordinal).ToList());
    }

    private static AppSpec? TryBuildApp(Compilation compilation, INamedTypeSymbol type, bool hasScreenSignals)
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

        if (string.IsNullOrWhiteSpace(neuronType) || (screenAttr is null && !isScreenSubclass && reacts.Count == 0))
        {
            return null;
        }

        var face = BuildFaceSpec(screenAttr, neuronType!);
        var handlers = hasScreenSignals && (screenAttr is not null || isScreenSubclass)
            ? CollectScreenHandlers(compilation, type)
            : new List<ScreenHandlerSpec>();

        return new AppSpec(
            type.ToDisplayString(FullTypeFormat),
            neuronType!,
            face,
            reacts.Distinct(StringComparer.Ordinal).ToList(),
            handlers);
    }

    private static FaceSpec? BuildFaceSpec(AttributeData? screenAttr, string defaultTitle)
    {
        if (screenAttr is null)
        {
            return null;
        }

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

        return new FaceSpec(title ?? defaultTitle, icon, category, dock, maximized);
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
                    alias,
                    firstParam.ToDisplayString(FullTypeFormat),
                    method.Name,
                    takesCt,
                    returnKind.Value));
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

        return Rules.FullName(returnType as INamedTypeSymbol) switch
        {
            "System.Threading.Tasks.Task" => HandlerReturnKind.Task,
            "System.Threading.Tasks.ValueTask" => HandlerReturnKind.ValueTask,
            _ => null,
        };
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
}
