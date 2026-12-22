using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Generators.Modules;

[Generator(LanguageNames.CSharp)]
public sealed class OsModuleRegistryGenerator : IIncrementalGenerator
{
    private const string ModuleBaseMetadataName = "IntoChat.OS.Modules.Module";
    private const string ModuleAttributeMetadataName = "IntoChat.OS.Modules.ModuleAttribute";
    private const string GeneratedModuleRegistryAttributeMetadataName = "IntoChat.OS.Modules.GeneratedModuleRegistryAttribute";
    internal const string RegisteredModuleAttributeMetadataName = "IntoChat.OS.Modules.RegisteredModuleAttribute";
    private const string ContractsAssemblyName = "IntoChat.OS.Contracts";
    private const string DigitalBrainAssemblyName = "DigitalBrain";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyModules = context.CompilationProvider.Select(static (compilation, ct) => FindLocalModules(compilation, ct));
        context.RegisterSourceOutput(assemblyModules, static (spc, modules) => OsModuleRegistryEmitter.EmitRegisteredModules(spc, modules));

        var registryTargets = context.SyntaxProvider.ForAttributeWithMetadataName(
                GeneratedModuleRegistryAttributeMetadataName,
                static (node, _) => node is MethodDeclarationSyntax,
                static (ctx, ct) => OsModuleRegistryEmitter.ExtractTarget(ctx, ct))
            .Where(static target => target is not null)
            .Select(static (target, _) => target!)
            .Collect();

        var allDiscoveredModules = context.CompilationProvider.Select(static (compilation, ct) => FindAllModules(compilation, ct));
        context.RegisterSourceOutput(
            registryTargets.Combine(allDiscoveredModules),
            static (spc, pair) => OsModuleRegistryEmitter.EmitRegistries(spc, pair.Left, pair.Right));
    }

    private static EquatableArray<string> FindLocalModules(Compilation compilation, CancellationToken ct)
    {
        var moduleBase = compilation.GetTypeByMetadataName(ModuleBaseMetadataName);
        var moduleAttr = compilation.GetTypeByMetadataName(ModuleAttributeMetadataName);
        var registeredAttr = compilation.GetTypeByMetadataName(RegisteredModuleAttributeMetadataName);
        if (moduleBase is null || moduleAttr is null || registeredAttr is null)
        {
            return EquatableArray<string>.Empty;
        }

        var found = new List<string>();
        CollectModules(compilation, compilation.Assembly, moduleBase, moduleAttr, found, ct);
        found.Sort(StringComparer.Ordinal);
        return new EquatableArray<string>(found.Distinct(StringComparer.Ordinal).ToImmutableArray());
    }

    private static EquatableArray<string> FindAllModules(Compilation compilation, CancellationToken ct)
    {
        var moduleBase = compilation.GetTypeByMetadataName(ModuleBaseMetadataName);
        var moduleAttr = compilation.GetTypeByMetadataName(ModuleAttributeMetadataName);
        if (moduleBase is null || moduleAttr is null)
        {
            return EquatableArray<string>.Empty;
        }

        var found = new List<string>();
        CollectModules(compilation, compilation.Assembly, moduleBase, moduleAttr, found, ct);

        var seenAssemblies = new HashSet<string>(StringComparer.Ordinal) { compilation.Assembly.Name };
        foreach (var referenced in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            ct.ThrowIfCancellationRequested();
            if (seenAssemblies.Add(referenced.Name) && ReferencesOsOrDigitalBrain(referenced))
            {
                CollectModules(compilation, referenced, moduleBase, moduleAttr, found, ct);
            }
        }

        found.Sort(StringComparer.Ordinal);
        return new EquatableArray<string>(found.Distinct(StringComparer.Ordinal).ToImmutableArray());
    }

    private static bool ReferencesOsOrDigitalBrain(IAssemblySymbol assembly)
    {
        if (string.Equals(assembly.Name, ContractsAssemblyName, StringComparison.Ordinal)
            || string.Equals(assembly.Name, DigitalBrainAssemblyName, StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var module in assembly.Modules)
        {
            foreach (var reference in module.ReferencedAssemblies)
            {
                if (string.Equals(reference.Name, ContractsAssemblyName, StringComparison.Ordinal)
                    || string.Equals(reference.Name, DigitalBrainAssemblyName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void CollectModules(
        Compilation compilation,
        IAssemblySymbol assembly,
        INamedTypeSymbol moduleBase,
        INamedTypeSymbol moduleAttr,
        List<string> results,
        CancellationToken ct)
    {
        var namespaces = new Stack<INamespaceSymbol>();
        namespaces.Push(assembly.GlobalNamespace);
        while (namespaces.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var ns = namespaces.Pop();
            foreach (var childNs in ns.GetNamespaceMembers())
            {
                namespaces.Push(childNs);
            }

            foreach (var type in ns.GetTypeMembers())
            {
                VisitType(compilation, type, moduleBase, moduleAttr, results, ct);
            }
        }
    }

    private static void VisitType(
        Compilation compilation,
        INamedTypeSymbol type,
        INamedTypeSymbol moduleBase,
        INamedTypeSymbol moduleAttr,
        List<string> results,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (type.DeclaredAccessibility != Accessibility.Public)
        {
            return;
        }

        if (IsConcreteProductModule(compilation, type, moduleBase, moduleAttr))
        {
            results.Add(type.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat));
        }

        foreach (var nested in type.GetTypeMembers())
        {
            VisitType(compilation, nested, moduleBase, moduleAttr, results, ct);
        }
    }

    private static bool IsConcreteProductModule(
        Compilation compilation,
        INamedTypeSymbol type,
        INamedTypeSymbol moduleBase,
        INamedTypeSymbol moduleAttr)
    {
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsStatic || type.Arity != 0)
        {
            return false;
        }

        if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
            || !OsSymbolHelpers.InheritsFrom(type, moduleBase)
            || !OsSymbolHelpers.HasAttribute(type, moduleAttr))
        {
            return false;
        }

        return type.InstanceConstructors.Any(
            static ctor => ctor.Parameters.Length == 0 && ctor.DeclaredAccessibility == Accessibility.Public);
    }
}
