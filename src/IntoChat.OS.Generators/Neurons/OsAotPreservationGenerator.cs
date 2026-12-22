using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Generators.Neurons;

[Generator(LanguageNames.CSharp)]
public sealed class OsAotPreservationGenerator : IIncrementalGenerator
{
    internal const string NeuronType = "IntoChat.OS.Neurons.Neuron";
    internal const string IModuleType = "IntoChat.OS.Modules.IModule";
    internal const string SignalType = "DigitalBrain.Signal";
    internal const string StateAttribute = "IntoChat.OS.StateAttribute";
    internal const string ExportableStateAttribute = "IntoChat.OS.State.ExportableStateAttribute";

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
        var decl = compilation.GetTypeByMetadataName("IntoChat.OS.Invocation.NeuronProxy");
        var init = decl?.GetMembers("Initialize").OfType<IMethodSymbol>().FirstOrDefault();
        var hasProxy = init is not null && compilation.IsSymbolAccessibleWithin(init, compilation.Assembly);
        return new CompilationFlags(hasProxy, hasOrleans, compilation.AssemblyName ?? "");
    }

    private static InspectedItem? Inspect(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var compilation = context.SemanticModel.Compilation;
        if (!IsIntoChatAssembly(compilation))
        {
            return null;
        }

        if (context.SemanticModel.GetDeclaredSymbol((BaseTypeDeclarationSyntax)context.Node, ct) is not INamedTypeSymbol symbol
            || !IsEligibleSymbol(symbol, compilation))
        {
            return null;
        }

        var hasOrleans = compilation.ReferencedAssemblyNames.Any(
            static a => string.Equals(a.Name, "Microsoft.Orleans.Serialization", StringComparison.OrdinalIgnoreCase));
        return BuildInspectedItem(symbol, compilation, hasOrleans);
    }

    private static bool IsIntoChatAssembly(Compilation compilation)
        => compilation.GetTypeByMetadataName(NeuronType) is not null
            || (compilation.AssemblyName?.StartsWith("IntoChat.", StringComparison.Ordinal) ?? false);

    private static InspectedItem? BuildInspectedItem(INamedTypeSymbol symbol, Compilation compilation, bool hasOrleans)
    {
        var isEnum = symbol.TypeKind == TypeKind.Enum;
        var isContractInterface = symbol.TypeKind == TypeKind.Interface && IsNeuronContract(symbol);
        var isDataRecordOrDto = !isContractInterface && IsDataRecordOrDto(symbol, hasOrleans);
        var registerJsonType = isEnum || isDataRecordOrDto;
        if (!ShouldKeep(symbol, isContractInterface, registerJsonType, hasOrleans))
        {
            return null;
        }

        var display = symbol.ToDisplayString(OsSymbolHelpers.BareTypeFormat);
        var proxy = isContractInterface ? OsAotProxyEmitter.TryBuildProxySpec(symbol, display, compilation.Assembly) : null;
        var referenced = OsAotJsonMetadataEmitter.CollectReferencedTypes(symbol, compilation, isContractInterface, isDataRecordOrDto, hasOrleans);

        return new InspectedItem(
            display,
            symbol.TypeKind == TypeKind.Interface,
            symbol.IsValueType,
            isEnum,
            registerJsonType && !OsAotJsonMetadataEmitter.ImplementsServiceOrGrain(symbol, hasOrleans),
            OsSymbolHelpers.DerivesFrom(symbol, NeuronType) || ImplementsIModule(symbol),
            proxy,
            new EquatableArray<DiscoveredType>(referenced));
    }

    private static bool IsEligibleSymbol(INamedTypeSymbol symbol, Compilation compilation)
    {
        if (symbol.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.Enum))
        {
            return false;
        }

        if ((symbol.IsAbstract && symbol.TypeKind != TypeKind.Interface) || symbol.IsGenericType || symbol.IsRefLikeType || symbol.IsStatic)
        {
            return false;
        }

        return SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly) && IsAccessibleInCompilation(symbol);
    }

    private static bool IsDataRecordOrDto(INamedTypeSymbol symbol, bool hasOrleans)
        => symbol.TypeKind is TypeKind.Class or TypeKind.Struct
            && (symbol.IsRecord
                || OsSymbolHelpers.DerivesFrom(symbol, SignalType)
                || OsSymbolHelpers.HasAttribute(symbol, StateAttribute)
                || OsSymbolHelpers.HasAttribute(symbol, ExportableStateAttribute)
                || (hasOrleans && OsSymbolHelpers.HasAttribute(symbol, "Orleans.GenerateSerializerAttribute")));

    private static bool ShouldKeep(INamedTypeSymbol symbol, bool isContractInterface, bool registerJsonType, bool hasOrleans)
        => isContractInterface
            || registerJsonType
            || ImplementsIModule(symbol)
            || OsSymbolHelpers.DerivesFrom(symbol, NeuronType)
            || (hasOrleans && HasOrleansRegistrationAttribute(symbol))
            || ImplementsOptionsOrPort(symbol, hasOrleans);

    private static bool ImplementsIModule(INamedTypeSymbol symbol)
        => symbol.AllInterfaces.Any(static iface => OsSymbolHelpers.FullName(iface) == IModuleType);

    private static bool HasOrleansRegistrationAttribute(INamedTypeSymbol symbol)
        => OsSymbolHelpers.HasAttribute(symbol, "Orleans.RegisterConverterAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "Orleans.RegisterCopierAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "Orleans.RegisterSerializerAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "Orleans.RegisterActivatorAttribute");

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
        => OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.Contracts.NeuronAliasAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.Contracts.DefaultNeuronTypeAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.Contracts.DefaultNeuronKeyAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.Contracts.ConnectionContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.Contracts.EntityContractAttribute")
            || OsSymbolHelpers.HasAttribute(symbol, "IntoChat.OS.CapabilityAttribute");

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
        if (items.IsDefaultOrEmpty)
        {
            return;
        }

        var distinct = items
            .GroupBy(static x => x.TypeDisplay, StringComparer.Ordinal)
            .Select(static g => g.First())
            .OrderBy(static x => x.TypeDisplay, StringComparer.Ordinal)
            .ToArray();

        context.AddSource("IntoChat.OS.AotPreservation.g.cs", OsAotJsonMetadataEmitter.EmitSource(distinct, flags.HasProxy, flags.AssemblyName));
    }
}
