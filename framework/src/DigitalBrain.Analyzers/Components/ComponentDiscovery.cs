using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

internal static class ComponentDiscovery
{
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

        CollectNamespace(compilation, hasScreenSignals, modules, apps, synapseByAlias, ct);

        modules.Sort(static (a, b) => string.CompareOrdinal(a.TypeDisplay, b.TypeDisplay));
        apps.Sort(static (a, b) => string.CompareOrdinal(a.TypeDisplay, b.TypeDisplay));
        var units = synapseByAlias
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => new UnitSpec(kv.Key, kv.Value.Distinct(StringComparer.Ordinal).ToList()))
            .ToList();

        var assemblyName = string.IsNullOrWhiteSpace(compilation.Assembly.Name) ? "GeneratedManifests" : compilation.Assembly.Name;
        return new AssemblyCatalog(assemblyName, modules, apps, units);
    }

    private static void CollectNamespace(
        Compilation compilation,
        bool hasScreenSignals,
        List<ModuleSpec> modules,
        List<AppSpec> apps,
        Dictionary<string, List<string>> synapseByAlias,
        CancellationToken ct)
    {
        var stack = new Stack<INamespaceSymbol>();
        stack.Push(compilation.Assembly.GlobalNamespace);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var ns = stack.Pop();
            foreach (var child in ns.GetNamespaceMembers()) { stack.Push(child); }
            foreach (var type in ns.GetTypeMembers()) { VisitType(compilation, type, hasScreenSignals, modules, apps, synapseByAlias, ct); }
        }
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
                if (TryBuildModule(type) is { } moduleSpec) { modules.Add(moduleSpec); }
                else if (ComponentScreenDiscovery.TryBuildApp(compilation, type, hasScreenSignals) is { } appSpec) { apps.Add(appSpec); }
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
            if (full is "DigitalBrain.Modules.ModuleAttribute" or "DigitalBrain.ModuleAttribute") { moduleAttr = attr; }
            else if (full is "DigitalBrain.Modules.ProvidesAttribute" or "DigitalBrain.ProvidesAttribute" && attr.ConstructorArguments.Length == 1)
            {
                AddProvidedTypes(attr.ConstructorArguments[0], provides);
            }
        }

        if (moduleAttr is null || moduleAttr.ConstructorArguments.Length == 0 || moduleAttr.ConstructorArguments[0].Value is not string moduleId || string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }
        return new ModuleSpec(type.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat), moduleId, provides.Distinct(StringComparer.Ordinal).ToList());
    }

    private static void AddProvidedTypes(TypedConstant arg, List<string> provides)
    {
        if (arg.Kind != TypedConstantKind.Array) { return; }
        foreach (var item in arg.Values)
        {
            if (item.Value is INamedTypeSymbol provided)
            {
                provides.Add(provided.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat));
            }
        }
    }

    private static void CollectSynapses(INamedTypeSymbol type, Dictionary<string, List<string>> synapseByAlias)
    {
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>().Where(static m => m.IsStatic))
        {
            foreach (var attr in method.GetAttributes())
            {
                if (Rules.FullName(attr.AttributeClass) == Rules.SynapseAttribute && attr.ConstructorArguments.Length > 0)
                {
                    AddSynapseEntry(attr, synapseByAlias);
                }
            }
        }
    }

    private static void AddSynapseEntry(AttributeData attr, Dictionary<string, List<string>> synapseByAlias)
    {
        var args = attr.ConstructorArguments;
        var hasSignal = args.Length > 1;
        var into = (hasSignal ? args[1] : args[0]).Value as string;
        if (string.IsNullOrWhiteSpace(into)) { return; }

        var slash = into!.IndexOf('/');
        var stateAlias = slash < 0 ? into : into.Substring(0, slash);
        if (!synapseByAlias.TryGetValue(stateAlias, out var signals))
        {
            signals = new List<string>();
            synapseByAlias[stateAlias] = signals;
        }

        if (hasSignal && args[0].Value is INamedTypeSymbol sigType)
        {
            signals.Add(sigType.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat));
        }
    }
}
