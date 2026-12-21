using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleShapeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.ModuleShape);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || !Rules.DerivesFrom(type, Rules.ModuleType)) { return; }

        if (!Rules.Has(type, Rules.ModuleAttribute))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.ModuleShape, type.Locations[0], type.Name, "carry [Module(id)]"));
        }
        var hasManifest = type.GetMembers("Manifest").OfType<IPropertySymbol>().Any(property =>
            property.IsStatic && property.DeclaredAccessibility == Accessibility.Public
            && (Rules.FullName(property.Type as INamedTypeSymbol) == Rules.ManifestType || Rules.FullName(property.Type as INamedTypeSymbol) == "DigitalBrain.ModuleManifest"));
        if (!hasManifest)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.ModuleShape, type.Locations[0], type.Name, "declare a public static ModuleManifest Manifest property"));
        }
    }
}

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OrleansAttributeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.OrleansOnIdentity);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var attributes = type.GetAttributes();
        if (!IsDigitalBrainIdentity(type, attributes)) { return; }
        var orleans = attributes.FirstOrDefault(data => Rules.IsOrleans(data.AttributeClass));
        if (orleans is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.OrleansOnIdentity, type.Locations[0], type.Name, Rules.FullName(orleans.AttributeClass)));
        }
    }

    private static bool IsDigitalBrainIdentity(INamedTypeSymbol type, ImmutableArray<AttributeData> attributes)
        => attributes.Any(data => Rules.IdentityAttributes.Contains(Rules.FullName(data.AttributeClass)))
            || Rules.Implements(type, Rules.NeuronInterface)
            || Rules.Implements(type, Rules.SynapseInterface)
            || Rules.DerivesFrom(type, Rules.NeuronBaseType)
            || Rules.DerivesFrom(type, Rules.SignalType);
}
