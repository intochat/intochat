using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PillarPurityAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics
        => ImmutableArray.Create(Rules.PillarPurity);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
    }

    private static void AnalyzeType(SymbolAnalysisContext context)
    {
        if (context.Symbol is not INamedTypeSymbol type || !IsDomainPillar(type))
        {
            return;
        }

        foreach (var attr in type.GetAttributes())
        {
            if (!Rules.IsOrleansAttribute(attr.AttributeClass))
            {
                continue;
            }

            var location = attr.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                ?? type.Locations[0];
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.PillarPurity,
                location,
                type.Name,
                attr.AttributeClass!.Name));
        }
    }

    private static bool IsDomainPillar(INamedTypeSymbol type)
        => Rules.Implements(type, "DigitalBrain.INeuron")
            || Rules.Implements(type, "DigitalBrain.ISynapse")
            || Rules.DerivesFrom(type, "DigitalBrain.Signal");
}
