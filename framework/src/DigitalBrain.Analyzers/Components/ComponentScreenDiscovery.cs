using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Components;

internal static class ComponentScreenDiscovery
{
    public static AppSpec? TryBuildApp(Compilation compilation, INamedTypeSymbol type, bool hasScreenSignals)
    {
        var (neuronType, screenAttr, reacts) = InspectAppAttributes(type);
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

        return new AppSpec(type.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat), neuronType!, face, reacts.Distinct(StringComparer.Ordinal).ToList(), handlers);
    }

    private static (string? NeuronType, AttributeData? ScreenAttr, List<string> Reacts) InspectAppAttributes(INamedTypeSymbol type)
    {
        string? neuronType = null;
        AttributeData? screenAttr = null;
        var reacts = new List<string>();
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var attr in current.GetAttributes())
            {
                var full = Rules.FullName(attr.AttributeClass);
                if (SymbolEqualityComparer.Default.Equals(current, type))
                {
                    if (full is "DigitalBrain.Neurons.NeuronAttribute" or "DigitalBrain.NeuronAttribute"
                        && attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string nType)
                    {
                        neuronType = nType;
                    }
                    else if (attr.AttributeClass?.Name == "ScreenAttribute") { screenAttr = attr; }
                }
                if (full is "DigitalBrain.Neurons.ReactsAttribute" or "DigitalBrain.ReactsAttribute"
                    && attr.ConstructorArguments.Length >= 2 && attr.ConstructorArguments[1].Value is INamedTypeSymbol signalType)
                {
                    reacts.Add(signalType.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat));
                }
            }
        }
        return (neuronType, screenAttr, reacts);
    }

    private static FaceSpec? BuildFaceSpec(AttributeData? screenAttr, string defaultTitle)
    {
        if (screenAttr is null) { return null; }
        string? title = null, icon = null, category = null;
        int? dock = null;
        var maximized = false;
        foreach (var named in screenAttr.NamedArguments)
        {
            switch (named.Key)
            {
                case "Title": title = named.Value.Value as string; break;
                case "Icon": icon = named.Value.Value as string; break;
                case "Category": category = named.Value.Value as string; break;
                case "Dock": if (named.Value.Value is int d && d >= 0) { dock = d; } break;
                case "Maximized": if (named.Value.Value is bool m) { maximized = m; } break;
                case "Launch": if (named.Value.Value is int launchInt && launchInt == 1) { maximized = true; } break;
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
                if (member is IMethodSymbol method && TryBuildHandler(compilation, method, seenAliases) is { } spec)
                {
                    handlers.Add(spec);
                }
            }
        }
        return handlers;
    }

    private static ScreenHandlerSpec? TryBuildHandler(Compilation compilation, IMethodSymbol method, HashSet<string> seenAliases)
    {
        if (method.IsStatic || method.MethodKind != MethodKind.Ordinary) { return null; }
        if (!Rules.Has(method, Rules.OnAttribute) && !Rules.Has(method, "DigitalBrain.OnAttribute")) { return null; }
        if (!compilation.IsSymbolAccessibleWithin(method, compilation.Assembly) || method.Parameters.Length is < 1 or > 2) { return null; }
        if (method.Parameters[0].Type is not INamedTypeSymbol firstParam || firstParam.IsAbstract || !Rules.IsOrDerivesFrom(firstParam, Rules.SignalType)) { return null; }

        var takesCt = method.Parameters.Length == 2;
        if (takesCt && Rules.FullName(method.Parameters[1].Type as INamedTypeSymbol) != "System.Threading.CancellationToken") { return null; }

        var returnKind = ClassifyReturnKind(method.ReturnType);
        if (returnKind is null) { return null; }

        var alias = ResolveSignalAlias(firstParam);
        return seenAliases.Add(alias)
            ? new ScreenHandlerSpec(alias, firstParam.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat), method.Name, takesCt, returnKind.Value)
            : null;
    }

    private static HandlerReturnKind? ClassifyReturnKind(ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Void) { return HandlerReturnKind.Void; }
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
}
