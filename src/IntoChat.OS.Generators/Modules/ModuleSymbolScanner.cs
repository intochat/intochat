using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Generators.Modules;

internal static class ModuleSymbolScanner
{
    public static AssemblyModulesModel ScanLocalAssembly(Compilation compilation, CancellationToken ct)
    {
        var assemblyName = compilation.AssemblyName ?? string.Empty;
        var isTest = IsTestAssembly(assemblyName);
        var isModuleAssembly = DeclaresModuleMetadata(compilation.Assembly);
        var iModule = compilation.GetTypeByMetadataName(OsModuleRegistryGenerator.IModuleMetadataName);
        var moduleAttr = compilation.GetTypeByMetadataName(OsModuleRegistryGenerator.ModuleAttributeMetadataName);

        var neuronTypes = new List<string>();
        var screens = new List<GeneratedScreenModel>();
        var signalTypes = new List<string>();
        var moduleSymbols = new List<INamedTypeSymbol>();

        WalkNamespace(compilation.Assembly.GlobalNamespace, type =>
        {
            ct.ThrowIfCancellationRequested();
            InspectAssemblyType(compilation, type, iModule, moduleAttr, neuronTypes, screens, signalTypes, moduleSymbols);
        });

        neuronTypes.Sort(StringComparer.Ordinal);
        screens.Sort(static (a, b) => string.CompareOrdinal(a.NeuronType, b.NeuronType));
        signalTypes.Sort(StringComparer.Ordinal);
        moduleSymbols.Sort(static (a, b) => string.CompareOrdinal(
            a.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat),
            b.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat)));

        var neuronsArr = new EquatableArray<string>(neuronTypes.Distinct(StringComparer.Ordinal).ToImmutableArray());
        var screensArr = new EquatableArray<GeneratedScreenModel>(screens.ToImmutableArray());
        var signalsArr = new EquatableArray<string>(signalTypes.Distinct(StringComparer.Ordinal).ToImmutableArray());

        var models = new List<LocalModuleModel>();
        foreach (var mod in moduleSymbols)
        {
            if (BuildLocalModuleModel(mod, moduleAttr, neuronsArr, screensArr, signalsArr) is { } built)
            {
                models.Add(built);
            }
        }

        var hasNeuronsOrScreens = neuronsArr.Length > 0 || screensArr.Length > 0;
        return new AssemblyModulesModel(assemblyName, isModuleAssembly, isTest, hasNeuronsOrScreens, new EquatableArray<LocalModuleModel>(models.ToImmutableArray()));
    }

    private static void InspectAssemblyType(
        Compilation compilation,
        INamedTypeSymbol type,
        INamedTypeSymbol? iModule,
        INamedTypeSymbol? moduleAttr,
        List<string> neuronTypes,
        List<GeneratedScreenModel> screens,
        List<string> signalTypes,
        List<INamedTypeSymbol> moduleSymbols)
    {
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsStatic || type.Arity != 0)
        {
            return;
        }

        if (iModule is not null && moduleAttr is not null
            && ImplementsInterface(type, iModule)
            && OsSymbolHelpers.HasAttribute(type, moduleAttr)
            && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
        {
            moduleSymbols.Add(type);
        }

        var fullDisplay = type.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat);
        var neuronAttr = FindAttribute(type, "IntoChat.OS.Neurons.NeuronAttribute");
        var screenAttr = FindAttribute(type, "IntoChat.OS.UI.ScreenAttribute");

        if (neuronAttr is not null)
        {
            neuronTypes.Add(fullDisplay);
        }

        if (screenAttr is not null && ExtractScreenModel(compilation, type, fullDisplay, neuronAttr, screenAttr) is { } screenModel)
        {
            screens.Add(screenModel);
        }

        if (OsSymbolHelpers.DerivesFrom(type, "DigitalBrain.Signal") && FindAttribute(type, "DigitalBrain.SignalAttribute") is not null)
        {
            signalTypes.Add(fullDisplay);
        }
    }

    private static GeneratedScreenModel? ExtractScreenModel(
        Compilation compilation,
        INamedTypeSymbol type,
        string fullDisplay,
        AttributeData? neuronAttr,
        AttributeData screenAttr)
    {
        var neuronType = GetFirstConstructorString(neuronAttr) ?? GetFirstConstructorString(screenAttr);
        if (string.IsNullOrEmpty(neuronType))
        {
            return null;
        }

        var appName = neuronType!.StartsWith("app.", StringComparison.Ordinal) ? neuronType.Substring(4) : neuronType;
        var title = GetNamedString(screenAttr, "Title");
        if (string.IsNullOrWhiteSpace(title))
        {
            title = appName;
        }

        var description = GetFirstConstructorString(FindAttribute(type, "System.ComponentModel.DescriptionAttribute")) ?? string.Empty;
        var icon = GetNamedString(screenAttr, "Icon");
        var category = GetNamedString(screenAttr, "Category");
        var dockRaw = GetNamedInt(screenAttr, "Dock") ?? -1;
        int? dock = dockRaw >= 0 ? dockRaw : null;
        var launchMode = GetNamedInt(screenAttr, "Launch") ?? 0;
        var isStudio = string.Equals(category, "Studio", StringComparison.OrdinalIgnoreCase)
            || string.Equals(category, "Studios", StringComparison.OrdinalIgnoreCase);
        var hasStaticBundle = type.GetMembers("Bundle")
            .OfType<IPropertySymbol>()
            .Any(p => p.IsStatic && !p.IsImplicitlyDeclared && p.GetMethod is not null
                && compilation.IsSymbolAccessibleWithin(p.GetMethod, compilation.Assembly));

        return new GeneratedScreenModel(fullDisplay, neuronType, appName, title!, description, icon, category, dock, launchMode, isStudio, hasStaticBundle);
    }

    private static LocalModuleModel? BuildLocalModuleModel(
        INamedTypeSymbol symbol,
        INamedTypeSymbol? moduleAttr,
        EquatableArray<string> neurons,
        EquatableArray<GeneratedScreenModel> screens,
        EquatableArray<string> signals)
    {
        var containers = OsModuleRegistryEmitter.CollectContainers(symbol);
        if (containers is null)
        {
            return null;
        }

        var attrData = moduleAttr is null ? null : symbol.GetAttributes().FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, moduleAttr));
        var moduleId = GetFirstConstructorString(attrData) ?? symbol.Name;
        var isPartial = symbol.DeclaringSyntaxReferences.Any(static r =>
            r.GetSyntax() is TypeDeclarationSyntax tds && tds.Modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword)));
        var declaresDescriptor = symbol.GetMembers("Descriptor").OfType<IPropertySymbol>().Any(static p => p.IsStatic && !p.IsImplicitlyDeclared);
        var hasConfigureDescriptor = symbol.GetMembers("ConfigureDescriptor").OfType<IMethodSymbol>().Any(static m => m.IsStatic && m.Parameters.Length == 1);
        var hasConfigureServices = symbol.GetMembers("ConfigureServices").OfType<IMethodSymbol>().Any(static m => m.IsStatic && m.Parameters.Length == 2);
        var ns = symbol.ContainingNamespace is { IsGlobalNamespace: false } n ? n.ToDisplayString() : null;

        return new LocalModuleModel(
            ns,
            new EquatableArray<TypeContainer>(containers.Value),
            OsModuleRegistryEmitter.AccessibilityText(symbol.DeclaredAccessibility),
            symbol.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat),
            moduleId,
            isPartial,
            declaresDescriptor,
            hasConfigureDescriptor,
            hasConfigureServices,
            neurons,
            screens,
            signals);
    }

    public static bool ImplementsInterface(INamedTypeSymbol type, INamedTypeSymbol targetInterface)
        => type.AllInterfaces.Any(iface => SymbolEqualityComparer.Default.Equals(iface, targetInterface));

    private static bool DeclaresModuleMetadata(IAssemblySymbol assembly)
    {
        foreach (var attr in assembly.GetAttributes())
        {
            if (OsSymbolHelpers.FullName(attr.AttributeClass) == "System.Reflection.AssemblyMetadataAttribute"
                && attr.ConstructorArguments.Length == 2
                && attr.ConstructorArguments[0].Value as string is "IntoChat.OS.Module" or "IntoChat.Module"
                && string.Equals(attr.ConstructorArguments[1].Value as string, "true", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsTestAssembly(string name)
        => name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf(".Tests.", StringComparison.OrdinalIgnoreCase) >= 0;

    private static AttributeData? FindAttribute(ISymbol symbol, string fullName)
        => symbol.GetAttributes().FirstOrDefault(a => OsSymbolHelpers.FullName(a.AttributeClass) == fullName);

    private static string? GetFirstConstructorString(AttributeData? attr)
        => attr is { ConstructorArguments.Length: > 0 } ? attr.ConstructorArguments[0].Value as string : null;

    private static string? GetNamedString(AttributeData attr, string name)
    {
        foreach (var pair in attr.NamedArguments)
        {
            if (pair.Key == name)
            {
                return pair.Value.Value as string;
            }
        }

        return null;
    }

    private static int? GetNamedInt(AttributeData attr, string name)
    {
        foreach (var pair in attr.NamedArguments)
        {
            if (pair.Key == name && pair.Value.Value is int v)
            {
                return v;
            }
        }

        return null;
    }

    public static void WalkNamespace(INamespaceSymbol root, Action<INamedTypeSymbol> visit)
    {
        var stack = new Stack<INamespaceSymbol>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var ns = stack.Pop();
            foreach (var child in ns.GetNamespaceMembers())
            {
                stack.Push(child);
            }

            foreach (var type in ns.GetTypeMembers())
            {
                WalkType(type, visit);
            }
        }
    }

    private static void WalkType(INamedTypeSymbol type, Action<INamedTypeSymbol> visit)
    {
        visit(type);
        foreach (var nested in type.GetTypeMembers())
        {
            WalkType(nested, visit);
        }
    }
}
