using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Neurons;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReentrancyJustificationAnalyzer : DiagnosticAnalyzer
{
    private const string ReentrantAttribute = "DigitalBrain.Neurons.ReentrantAttribute";
    private const int MinJustificationLength = 10;

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.ReentrancyJustification);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var reentrantData = FindReentrantAttribute(type);
        if (reentrantData is null)
        {
            return;
        }

        if (TestProjectExclusion.IsTestProject(context.Compilation, context.Options) ||
            TestProjectExclusion.IsInTestScope(type, context.Compilation, context.Options))
        {
            return;
        }

        if (HasValidJustification(reentrantData))
        {
            return;
        }

        var loc = type.Locations.Length > 0 ? type.Locations[0] : Location.None;
        context.ReportDiagnostic(Diagnostic.Create(Rules.ReentrancyJustification, loc, type.Name));
    }

    private static AttributeData? FindReentrantAttribute(INamedTypeSymbol type)
    {
        foreach (var data in type.GetAttributes())
        {
            var name = Rules.FullName(data.AttributeClass);
            if (name == ReentrantAttribute || name == "DigitalBrain.ReentrantAttribute")
            {
                return data;
            }
        }
        return null;
    }

    private static bool HasValidJustification(AttributeData data)
    {
        foreach (var named in data.NamedArguments)
        {
            if (named.Key == "Justification" &&
                named.Value.Value is string text &&
                text.Trim().Length >= MinJustificationLength)
            {
                return true;
            }
        }
        return false;
    }
}
