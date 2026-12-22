using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace IntoChat.OS.Generators.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RepoSyntaxHygieneAnalyzer : DiagnosticAnalyzer
{
    private const int MaxFileLines = 250;
    private const int MaxMethodLines = 30;

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        RepoHygieneDescriptors.ZeroComments,
        RepoHygieneDescriptors.FileLength,
        RepoHygieneDescriptors.MethodLength,
        RepoHygieneDescriptors.SuppressionAndEmptyCatch,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        var path = context.Tree.FilePath;
        if (RepoHygieneDescriptors.IsGeneratedPath(path))
        {
            return;
        }

        var fileName = string.IsNullOrEmpty(path) ? "source" : Path.GetFileName(path);
        CheckFileLength(context, fileName);

        var root = context.Tree.GetRoot(context.CancellationToken);
        CheckTrivia(context, root, fileName);
        CheckNodes(context, root);
    }

    private static void CheckFileLength(SyntaxTreeAnalysisContext context, string fileName)
    {
        var count = context.Tree.GetText(context.CancellationToken).Lines.Count;
        if (count <= MaxFileLines)
        {
            return;
        }

        var location = Location.Create(context.Tree, new TextSpan(0, 0));
        context.ReportDiagnostic(Diagnostic.Create(RepoHygieneDescriptors.FileLength, location, fileName, count));
    }

    private static void CheckTrivia(SyntaxTreeAnalysisContext context, SyntaxNode root, string fileName)
    {
        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (IsComment(trivia))
            {
                context.ReportDiagnostic(Diagnostic.Create(RepoHygieneDescriptors.ZeroComments, trivia.GetLocation(), fileName));
                continue;
            }

            if (trivia.GetStructure() is PragmaWarningDirectiveTriviaSyntax pragma
                && pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    RepoHygieneDescriptors.SuppressionAndEmptyCatch,
                    pragma.GetLocation(),
                    "#pragma warning disable"));
            }
        }
    }

    private static void CheckNodes(SyntaxTreeAnalysisContext context, SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is CatchClauseSyntax catchClause)
            {
                if (catchClause.Block.Statements.Count == 0)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        RepoHygieneDescriptors.SuppressionAndEmptyCatch,
                        catchClause.CatchKeyword.GetLocation(),
                        "empty catch"));
                }

                continue;
            }

            if (IsMeasuredMember(node))
            {
                CheckMethodLength(context, node);
            }
        }
    }

    private static void CheckMethodLength(SyntaxTreeAnalysisContext context, SyntaxNode node)
    {
        var lineSpan = node.GetLocation().GetLineSpan();
        var lineCount = lineSpan.EndLinePosition.Line - lineSpan.StartLinePosition.Line + 1;
        if (lineCount <= MaxMethodLines)
        {
            return;
        }

        var (name, location) = DescribeMember(node);
        context.ReportDiagnostic(Diagnostic.Create(RepoHygieneDescriptors.MethodLength, location, name, lineCount));
    }

    private static bool IsMeasuredMember(SyntaxNode node)
        => node.Kind() is SyntaxKind.MethodDeclaration
            or SyntaxKind.ConstructorDeclaration
            or SyntaxKind.DestructorDeclaration
            or SyntaxKind.OperatorDeclaration
            or SyntaxKind.ConversionOperatorDeclaration
            or SyntaxKind.LocalFunctionStatement;

    private static (string Name, Location Location) DescribeMember(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax method => (method.Identifier.ValueText, method.Identifier.GetLocation()),
        ConstructorDeclarationSyntax ctor => (ctor.Identifier.ValueText, ctor.Identifier.GetLocation()),
        DestructorDeclarationSyntax dtor => ("~" + dtor.Identifier.ValueText, dtor.Identifier.GetLocation()),
        OperatorDeclarationSyntax op => ("operator " + op.OperatorToken.Text, op.OperatorToken.GetLocation()),
        ConversionOperatorDeclarationSyntax conv => ("operator " + conv.Type, conv.Type.GetLocation()),
        LocalFunctionStatementSyntax local => (local.Identifier.ValueText, local.Identifier.GetLocation()),
        _ => ("method", node.GetLocation()),
    };

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);
}
