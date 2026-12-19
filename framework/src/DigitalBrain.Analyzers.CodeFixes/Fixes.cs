using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DigitalBrain.Analyzers.Screens;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace DigitalBrain.Analyzers.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(EmptyCatchFix)), Shared]
public sealed class EmptyCatchFix : CodeFixProvider
{
    public const string Key = "DB0022.Rethrow";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(ScreenRules.SwallowingCatch.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent?.FirstAncestorOrSelf<CatchClauseSyntax>() is not { } clause) { continue; }
            context.RegisterCodeFix(CodeAction.Create("Rethrow", ct => Fix(context.Document, clause, ct), Key), diagnostic);
        }
    }

    private static async Task<Document> Fix(Document document, CatchClauseSyntax clause, CancellationToken cancellation)
    {
        var block = clause.Block.WithStatements(SingletonList<StatementSyntax>(ThrowStatement()))
            .WithAdditionalAnnotations(Formatter.Annotation);
        var root = await document.GetSyntaxRootAsync(cancellation).ConfigureAwait(false);
        var changed = document.WithSyntaxRoot(root!.ReplaceNode(clause.Block, block));
        return await Formatter.FormatAsync(changed, Formatter.Annotation, cancellationToken: cancellation).ConfigureAwait(false);
    }
}

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SpecCommentFix)), Shared]
public sealed class SpecCommentFix : CodeFixProvider
{
    public const string Key = "DB0027.CreateSpecFile";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(ScreenRules.MissingSpec.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root?.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } type) { continue; }
            var name = type.Identifier.ValueText;
            context.RegisterCodeFix(CodeAction.Create("Create " + name + ".spec.md", ct => Fix(context.Document, type, ct), Key), diagnostic);
        }
    }

    public static string Stub(string name, IEnumerable<string> operations)
    {
        var list = string.Join(", ", operations);
        return "# " + name + "\n\nRole: Optional\nShipped: false\n" + (list.Length > 0 ? "Operations: " + list + "\n" : string.Empty)
            + "\nDescribe what " + name + " does and add one \"## Scenario:\" section per behaviour.\n";
    }

    private static async Task<Solution> Fix(Document document, TypeDeclarationSyntax type, CancellationToken cancellation)
    {
        var model = await document.GetSemanticModelAsync(cancellation).ConfigureAwait(false);
        var operations = CollectOperations(model, type, cancellation);
        var name = type.Identifier.ValueText;
        var fileName = name + ".spec.md";
        var directory = Path.GetDirectoryName(document.FilePath);
        var filePath = string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
        var existing = document.Project.AdditionalDocuments.FirstOrDefault(d =>
            string.Equals(d.Name, fileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(d.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return document.Project.Solution;
        }

        var added = document.Project.AddAdditionalDocument(fileName, SourceText.From(Stub(name, operations)), document.Folders, filePath);
        return added.Project.Solution;
    }

    private static List<string> CollectOperations(SemanticModel? model, TypeDeclarationSyntax type, CancellationToken cancellation)
    {
        var operations = new List<string>();
        if (model?.GetDeclaredSymbol(type, cancellation) is not { } symbol)
        {
            return operations;
        }

        foreach (var method in symbol.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.GetAttributes().Any(static a => a.AttributeClass?.ToDisplayString() is "DigitalBrain.OnAttribute" or "DigitalBrain.Neurons.OnAttribute"))
            {
                operations.Add(DigitalBrain.Screens.SpecComment.NormalizeOperation(method.Name));
            }
        }
        return operations;
    }
}

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TurnContinuationFix)), Shared]
public sealed class TurnContinuationFix : CodeFixProvider
{
    public const string Key = "DB0050.StayOnTheTurn";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(Rules.TurnContinuation.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root?.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<InvocationExpressionSyntax>() is not { ArgumentList.Arguments.Count: > 0 } invocation) { continue; }
            context.RegisterCodeFix(CodeAction.Create("Stay on the neuron's turn", ct => Fix(context.Document, invocation, ct), Key), diagnostic);
        }
    }

    private static async Task<Document> Fix(Document document, InvocationExpressionSyntax invocation, CancellationToken cancellation)
    {
        var argument = invocation.ArgumentList.Arguments[invocation.ArgumentList.Arguments.Count - 1];
        var model = await document.GetSemanticModelAsync(cancellation).ConfigureAwait(false);
        ExpressionSyntax replacement = model?.GetTypeInfo(argument.Expression, cancellation).ConvertedType?.SpecialType == SpecialType.System_Boolean
            ? LiteralExpression(SyntaxKind.TrueLiteralExpression)
            : BinaryExpression(SyntaxKind.BitwiseOrExpression, ParseExpression("System.Threading.Tasks.ConfigureAwaitOptions.ContinueOnCapturedContext"), argument.Expression.WithoutTrivia())
                .WithAdditionalAnnotations(Simplifier.Annotation);
        var root = await document.GetSyntaxRootAsync(cancellation).ConfigureAwait(false);
        var changed = document.WithSyntaxRoot(root!.ReplaceNode(argument.Expression, replacement.WithTriviaFrom(argument.Expression)));
        return await Simplifier.ReduceAsync(changed, Simplifier.Annotation, cancellationToken: cancellation).ConfigureAwait(false);
    }
}
