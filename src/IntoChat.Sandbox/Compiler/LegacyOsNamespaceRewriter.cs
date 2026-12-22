using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.Modules.Apps;

internal sealed class LegacyOsNamespaceRewriter : CSharpSyntaxRewriter
{
    public static SyntaxTree Normalize(SyntaxTree tree, CSharpParseOptions parseOptions)
    {
        var root = tree.GetRoot();
        var rewritten = new LegacyOsNamespaceRewriter().Visit(root);
        return ReferenceEquals(root, rewritten)
            ? tree
            : CSharpSyntaxTree.Create((CSharpSyntaxNode)rewritten, parseOptions, tree.FilePath, tree.Encoding);
    }

    public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
    {
        if (IsLegacyIntoChatOsPrefix(node))
        {
            return SyntaxFactory.IdentifierName("IntoChat").WithTriviaFrom(node);
        }

        return base.VisitQualifiedName(node);
    }

    private static bool IsLegacyIntoChatOsPrefix(QualifiedNameSyntax node)
        => string.Equals(node.Right.Identifier.ValueText, "OS", StringComparison.Ordinal)
            && (node.Left is IdentifierNameSyntax { Identifier.ValueText: "IntoChat" }
                || node.Left is AliasQualifiedNameSyntax
                {
                    Alias.Identifier.ValueText: "global",
                    Name.Identifier.ValueText: "IntoChat"
                });
}
