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
    internal const string IModuleMetadataName = "IntoChat.OS.Modules.IModule";
    internal const string ModuleAttributeMetadataName = "IntoChat.OS.Modules.ModuleAttribute";
    internal const string IntoChatModuleAttributeMetadataName = "IntoChat.OS.Modules.IntoChatModuleAttribute";
    private const string GeneratedModuleRegistryAttributeMetadataName = "IntoChat.OS.Modules.GeneratedModuleRegistryAttribute";
    private const string ContractsAssemblyName = "IntoChat.OS.Contracts";
    private const string DigitalBrainAssemblyName = "DigitalBrain";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var localAssemblyModel = context.CompilationProvider.Select(static (compilation, ct) => ModuleSymbolScanner.ScanLocalAssembly(compilation, ct));
        context.RegisterSourceOutput(localAssemblyModel, static (spc, model) => ModuleDescriptorEmitter.EmitModulePartials(spc, model));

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

    private static EquatableArray<string> FindAllModules(Compilation compilation, CancellationToken ct)
    {
        var iModule = compilation.GetTypeByMetadataName(IModuleMetadataName);
        var moduleAttr = compilation.GetTypeByMetadataName(ModuleAttributeMetadataName);
        if (iModule is null || moduleAttr is null)
        {
            return EquatableArray<string>.Empty;
        }

        var found = new List<string>();
        CollectModules(compilation, compilation.Assembly, iModule, moduleAttr, found, ct);

        var seenAssemblies = new HashSet<string>(StringComparer.Ordinal) { compilation.Assembly.Name };
        foreach (var referenced in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            ct.ThrowIfCancellationRequested();
            if (seenAssemblies.Add(referenced.Name) && ReferencesOsOrDigitalBrain(referenced))
            {
                CollectModules(compilation, referenced, iModule, moduleAttr, found, ct);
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
        INamedTypeSymbol iModule,
        INamedTypeSymbol moduleAttr,
        List<string> results,
        CancellationToken ct)
    {
        ModuleSymbolScanner.WalkNamespace(assembly.GlobalNamespace, type =>
        {
            ct.ThrowIfCancellationRequested();
            if (type.DeclaredAccessibility == Accessibility.Public
                && type.TypeKind == TypeKind.Class && !type.IsAbstract && !type.IsStatic && type.Arity == 0
                && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
                && ModuleSymbolScanner.ImplementsInterface(type, iModule)
                && OsSymbolHelpers.HasAttribute(type, moduleAttr))
            {
                results.Add(type.ToDisplayString(OsSymbolHelpers.NonGenericFullFormat));
            }
        });
    }
}
