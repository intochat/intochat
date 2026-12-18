using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Hygiene;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SuppressionAndEmptyCatchAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.SuppressionAndEmptyCatch);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        var path = context.Tree.FilePath;
        if (GeneratedFileFilter.IsGeneratedPath(path) ||
            GeneratedFileFilter.IsBehaviorScriptPath(path) ||
            GeneratedFileFilter.IsAnalyzerPayloadFile(path))
        {
            return;
        }

        var root = context.Tree.GetRoot(context.CancellationToken);

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (trivia.GetStructure() is PragmaWarningDirectiveTriviaSyntax pragma &&
                pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.SuppressionAndEmptyCatch, pragma.GetLocation(), "#pragma warning disable"));
            }
        }

        foreach (var clause in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            if (clause.Block.Statements.Count == 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.SuppressionAndEmptyCatch, clause.CatchKeyword.GetLocation(), "empty catch"));
            }
        }
    }
}
