using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DigitalBrain.Analyzers.Hygiene;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MethodLengthAnalyzer : DiagnosticAnalyzer
{
    private const int MaxMethodLines = 30;

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.MethodLength);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(
            AnalyzeMethod,
            SyntaxKind.MethodDeclaration,
            SyntaxKind.ConstructorDeclaration,
            SyntaxKind.DestructorDeclaration,
            SyntaxKind.OperatorDeclaration,
            SyntaxKind.ConversionOperatorDeclaration,
            SyntaxKind.LocalFunctionStatement);
    }

    private static void AnalyzeMethod(SyntaxNodeAnalysisContext context)
    {
        if (GeneratedFileFilter.IsGeneratedPath(context.Node.SyntaxTree.FilePath))
        {
            return;
        }

        var lineSpan = context.Node.GetLocation().GetLineSpan();
        var lineCount = lineSpan.EndLinePosition.Line - lineSpan.StartLinePosition.Line + 1;
        if (lineCount <= MaxMethodLines)
        {
            return;
        }

        var (name, location) = Describe(context.Node);
        context.ReportDiagnostic(Diagnostic.Create(Rules.MethodLength, location, name, lineCount));
    }

    private static (string Name, Location Location) Describe(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax method => (method.Identifier.ValueText, method.Identifier.GetLocation()),
        ConstructorDeclarationSyntax ctor => (ctor.Identifier.ValueText, ctor.Identifier.GetLocation()),
        DestructorDeclarationSyntax dtor => ("~" + dtor.Identifier.ValueText, dtor.Identifier.GetLocation()),
        OperatorDeclarationSyntax op => ("operator " + op.OperatorToken.Text, op.OperatorToken.GetLocation()),
        ConversionOperatorDeclarationSyntax conv => ("operator " + conv.Type, conv.Type.GetLocation()),
        LocalFunctionStatementSyntax local => (local.Identifier.ValueText, local.Identifier.GetLocation()),
        _ => ("method", node.GetLocation()),
    };
}
