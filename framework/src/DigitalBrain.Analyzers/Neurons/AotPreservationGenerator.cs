using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DigitalBrain.Analyzers.Neurons;

[Generator(LanguageNames.CSharp)]
public sealed class AotPreservationGenerator : IIncrementalGenerator
{
    private sealed record CompilationFlags(bool HasProxy, bool HasOrleansSerialization, string AssemblyName)
    {
        public bool HasProxy { get; } = HasProxy;
        public bool HasOrleansSerialization { get; } = HasOrleansSerialization;
        public string AssemblyName { get; } = AssemblyName;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var flags = context.CompilationProvider.Select(static (comp, _) => BuildFlags(comp));
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => node is BaseTypeDeclarationSyntax,
                static (ctx, ct) => Inspect(ctx, ct))
            .Where(static item => item is not null)
            .Select(static (item, _) => item!)
            .Collect();

        context.RegisterSourceOutput(
            types.Combine(flags),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right));
    }

    private static CompilationFlags BuildFlags(Compilation compilation)
    {
        var hasOrleans = compilation.ReferencedAssemblyNames.Any(
            static a => string.Equals(a.Name, "Microsoft.Orleans.Serialization", StringComparison.OrdinalIgnoreCase));
        var decl = compilation.GetTypeByMetadataName("DigitalBrain.Invocation.NeuronProxy");
        var init = decl?.GetMembers("Initialize").OfType<IMethodSymbol>().FirstOrDefault();
        var hasProxy = init is not null && compilation.IsSymbolAccessibleWithin(init, compilation.Assembly);
        return new CompilationFlags(hasProxy, hasOrleans, compilation.AssemblyName ?? "");
    }

    private static InspectedItem? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (context.SemanticModel.GetDeclaredSymbol((BaseTypeDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || !IsEligibleSymbol(symbol, compilation))
        {
            return null;
        }

        var hasOrleans = compilation.ReferencedAssemblyNames.Any(
            static a => string.Equals(a.Name, "Microsoft.Orleans.Serialization", StringComparison.OrdinalIgnoreCase));
        return BuildInspectedItem(symbol, compilation, hasOrleans);
    }

    private static InspectedItem? BuildInspectedItem(INamedTypeSymbol symbol, Compilation compilation, bool hasOrleans)
    {
        var isEnum = symbol.TypeKind == TypeKind.Enum;
        var isContractInterface = symbol.TypeKind == TypeKind.Interface && IsNeuronContract(symbol);
        var isDataRecordOrDto = !isContractInterface && IsDataRecordOrDto(symbol, hasOrleans);
        var registerJsonType = isEnum || isDataRecordOrDto;
        if (!ShouldKeep(symbol, isContractInterface, registerJsonType, hasOrleans)) { return null; }

        var display = symbol.ToDisplayString(AnalyzerSymbolHelpers.BareTypeFormat);
        var proxy = isContractInterface ? AotProxyEmitter.TryBuildProxySpec(symbol, display, compilation.Assembly) : null;
        var referenced = AotJsonMetadataEmitter.CollectReferencedTypes(symbol, compilation, isContractInterface, isDataRecordOrDto, hasOrleans);

        return new InspectedItem(
            display,
            symbol.TypeKind == TypeKind.Interface,
            symbol.IsValueType,
            isEnum,
            registerJsonType && !AotJsonMetadataEmitter.ImplementsServiceOrGrain(symbol, hasOrleans),
            Rules.DerivesFrom(symbol, Rules.NeuronType) || Rules.DerivesFrom(symbol, Rules.ModuleType),
            proxy,
            new EquatableArray<DiscoveredType>(referenced));
    }

    private static bool IsEligibleSymbol(INamedTypeSymbol symbol, Compilation compilation)
    {
        if (symbol.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.Enum)) { return false; }
        if ((symbol.IsAbstract && symbol.TypeKind != TypeKind.Interface) || symbol.IsGenericType || symbol.IsRefLikeType || symbol.IsStatic) { return false; }
        return SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly) && IsAccessibleInCompilation(symbol);
    }

    private static bool IsDataRecordOrDto(INamedTypeSymbol symbol, bool hasOrleans)
        => symbol.TypeKind is TypeKind.Class or TypeKind.Struct
            && (symbol.IsRecord
                || Rules.DerivesFrom(symbol, Rules.SignalType)
                || Rules.Has(symbol, Rules.StateAttribute)
                || Rules.Has(symbol, "DigitalBrain.State.ExportableStateAttribute")
                || (hasOrleans && Rules.Has(symbol, "Orleans.GenerateSerializerAttribute")));

    private static bool ShouldKeep(INamedTypeSymbol symbol, bool isContractInterface, bool registerJsonType, bool hasOrleans)
        => isContractInterface
            || registerJsonType
            || Rules.DerivesFrom(symbol, Rules.ModuleType)
            || Rules.DerivesFrom(symbol, Rules.NeuronType)
            || (hasOrleans && HasOrleansRegistrationAttribute(symbol))
            || ImplementsOptionsOrPort(symbol, hasOrleans);

    private static bool HasOrleansRegistrationAttribute(INamedTypeSymbol symbol)
        => Rules.Has(symbol, "Orleans.RegisterConverterAttribute")
            || Rules.Has(symbol, "Orleans.RegisterCopierAttribute")
            || Rules.Has(symbol, "Orleans.RegisterSerializerAttribute")
            || Rules.Has(symbol, "Orleans.RegisterActivatorAttribute");

    private static bool IsAccessibleInCompilation(INamedTypeSymbol symbol)
    {
        for (var cur = symbol; cur is not null; cur = cur.ContainingType)
        {
            if ((cur.DeclaredAccessibility != Accessibility.Public && cur.DeclaredAccessibility != Accessibility.Internal) || cur.IsGenericType)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsNeuronContract(INamedTypeSymbol symbol)
        => Rules.Has(symbol, "DigitalBrain.Contracts.NeuronAliasAttribute")
            || Rules.Has(symbol, "DigitalBrain.Contracts.DefaultNeuronTypeAttribute")
            || Rules.Has(symbol, "DigitalBrain.Contracts.DefaultNeuronKeyAttribute")
            || Rules.Has(symbol, "DigitalBrain.Contracts.ConnectionContractAttribute")
            || Rules.Has(symbol, "DigitalBrain.Contracts.EntityContractAttribute")
            || Rules.Has(symbol, "DigitalBrain.CapabilityAttribute");

    private static bool ImplementsOptionsOrPort(INamedTypeSymbol symbol, bool hasOrleans)
    {
        if (symbol.Name.EndsWith("Options", StringComparison.Ordinal)
            || symbol.Name.EndsWith("Port", StringComparison.Ordinal)
            || symbol.Name.EndsWith("PriceList", StringComparison.Ordinal)
            || (hasOrleans && symbol.Name.EndsWith("Surrogate", StringComparison.Ordinal)))
        {
            return true;
        }

        foreach (var iface in symbol.AllInterfaces)
        {
            if (iface.Name == "IModuleOptions"
                || (hasOrleans && (iface.Name.StartsWith("IGrainWith", StringComparison.Ordinal) || iface.Name == "ISystemTarget")))
            {
                return true;
            }
        }
        return false;
    }

    private static void Emit(SourceProductionContext context, ImmutableArray<InspectedItem> items, CompilationFlags flags)
    {
        if (items.IsDefaultOrEmpty) { return; }
        var distinct = items
            .GroupBy(static x => x.TypeDisplay, StringComparer.Ordinal)
            .Select(static g => g.First())
            .OrderBy(static x => x.TypeDisplay, StringComparer.Ordinal)
            .ToArray();

        context.AddSource("DigitalBrain.AotPreservation.g.cs", AotJsonMetadataEmitter.EmitSource(distinct, flags.HasProxy, flags.AssemblyName));
    }
}
