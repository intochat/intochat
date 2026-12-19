using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Hygiene;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ZeroCommentsAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.ZeroComments);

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
        var fileName = string.IsNullOrEmpty(path) ? "source" : Path.GetFileName(path);

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false))
        {
            if (IsComment(trivia))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.ZeroComments, trivia.GetLocation(), fileName));
            }
        }
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
}
