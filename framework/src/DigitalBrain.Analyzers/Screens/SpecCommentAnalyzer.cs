using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Screens;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SpecCommentAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(ScreenRules.MissingSpec);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!ScreenRules.IsScreen(type) || type.IsAbstract) { return; }

        if (SpecSource.Find(type, context.Options, context.CancellationToken) is not null) { return; }

        context.ReportDiagnostic(Diagnostic.Create(ScreenRules.MissingSpec, type.Locations[0], type.Name));
    }
}
