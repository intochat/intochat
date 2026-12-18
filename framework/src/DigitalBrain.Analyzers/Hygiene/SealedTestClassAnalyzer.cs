using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Hygiene;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SealedTestClassAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.SealedTestClass);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.IsSealed || IsAllGenerated(type))
        {
            return;
        }

        if (!HasTestMethod(type))
        {
            return;
        }

        var location = type.Locations.Length > 0 ? type.Locations[0] : Location.None;
        context.ReportDiagnostic(Diagnostic.Create(Rules.SealedTestClass, location, type.Name));
    }

    private static bool IsAllGenerated(INamedTypeSymbol type)
    {
        if (type.DeclaringSyntaxReferences.Length == 0)
        {
            return true;
        }

        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (!GeneratedFileFilter.IsGeneratedPath(reference.SyntaxTree.FilePath))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasTestMethod(INamedTypeSymbol type)
    {
        foreach (var member in type.GetMembers())
        {
            if (member is not IMethodSymbol method) { continue; }
            foreach (var attribute in method.GetAttributes())
            {
                if (IsTestAttribute(attribute.AttributeClass))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsTestAttribute(INamedTypeSymbol? attribute)
    {
        for (var current = attribute; current is not null; current = current.BaseType)
        {
            var name = Rules.FullName(current);
            if (name == "Xunit.FactAttribute" || name == "Xunit.TheoryAttribute")
            {
                return true;
            }
        }

        return false;
    }
}
