using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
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
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace DigitalBrain.Analyzers.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(TypedRecordFix)), Shared]
public sealed class TypedRecordFix : CodeFixProvider
{
    public const string Key = "DB0025.TypedRecord";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(ScreenRules.HandWrittenJson.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var invocation = node?.FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (invocation?.ArgumentList.Arguments.FirstOrDefault()?.Expression is not AnonymousObjectCreationExpressionSyntax anonymous) { continue; }
            if (node?.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } owner) { continue; }
            context.RegisterCodeFix(
                CodeAction.Create("Declare a nested record for the payload", ct => Fix(context.Document, owner, anonymous, invocation, ct), Key),
                diagnostic);
        }
    }

    private static async Task<Document> Fix(
        Document document,
        TypeDeclarationSyntax owner,
        AnonymousObjectCreationExpressionSyntax anonymous,
        InvocationExpressionSyntax invocation,
        CancellationToken cancellation)
    {
        var root = await document.GetSyntaxRootAsync(cancellation).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellation).ConfigureAwait(false);
        if (root is null || model is null) { return document; }

        var recordName = (invocation.FirstAncestorOrSelf<MethodDeclarationSyntax>()?.Identifier.ValueText ?? "Action") + "Payload";
        var (parameters, arguments) = CollectMembers(model, anonymous, cancellation);

        var record = RecordDeclaration(Token(SyntaxKind.RecordKeyword), Identifier(recordName))
            .WithModifiers(TokenList(Token(SyntaxKind.PrivateKeyword), Token(SyntaxKind.SealedKeyword)))
            .WithParameterList(ParameterList(SeparatedList(parameters)))
            .WithSemicolonToken(Token(SyntaxKind.SemicolonToken))
            .WithAdditionalAnnotations(Formatter.Annotation);

        var creation = ObjectCreationExpression(IdentifierName(recordName))
            .WithArgumentList(ArgumentList(SeparatedList(arguments)))
            .WithTriviaFrom(anonymous);

        var next = owner.ReplaceNode(anonymous, creation).AddMembers(record);
        var changed = document.WithSyntaxRoot(root.ReplaceNode(owner, next));
        return await Formatter.FormatAsync(changed, Formatter.Annotation, cancellationToken: cancellation).ConfigureAwait(false);
    }

    private static (List<ParameterSyntax> Parameters, List<ArgumentSyntax> Arguments) CollectMembers(
        SemanticModel model,
        AnonymousObjectCreationExpressionSyntax anonymous,
        CancellationToken cancellation)
    {
        var parameters = new List<ParameterSyntax>();
        var arguments = new List<ArgumentSyntax>();
        foreach (var declarator in anonymous.Initializers)
        {
            var propertyName = declarator.NameEquals?.Name.Identifier.ValueText
                ?? (declarator.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText
                ?? (declarator.Expression as IdentifierNameSyntax)?.Identifier.ValueText
                ?? "Value";
            var typeName = model.GetTypeInfo(declarator.Expression, cancellation).Type?.ToMinimalDisplayString(model, declarator.SpanStart) ?? "object";
            parameters.Add(Parameter(Identifier(propertyName)).WithType(ParseTypeName(typeName)));
            arguments.Add(Argument(declarator.Expression.WithoutTrivia()));
        }
        return (parameters, arguments);
    }
}
