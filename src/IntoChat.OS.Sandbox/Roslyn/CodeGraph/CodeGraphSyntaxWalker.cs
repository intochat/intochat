using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal static class CodeGraphSyntaxWalker
{
    public sealed record ParsedSourceFile(
        string RelativePath,
        string? Namespace,
        IReadOnlyList<CodeSymbolNode> Symbols,
        IReadOnlyList<CodeCallerNode> Calls,
        IReadOnlyList<CodeOutlineMember> Outline);

    public sealed record RepositorySnapshot(
        IReadOnlyList<CodeSymbolNode> Symbols,
        IReadOnlyList<CodeCallerNode> Calls);

    public static ParsedSourceFile ParseSourceFile(string relativePath, string sourceText, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var root = CSharpSyntaxTree.ParseText(sourceText, cancellationToken: ct).GetCompilationUnitRoot(ct);
        var ns = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString();
        var symbols = new List<CodeSymbolNode>();
        var calls = new List<CodeCallerNode>();
        var outline = new List<CodeOutlineMember>();
        WalkMembers(root.Members, ns ?? string.Empty, relativePath, depth: 0, symbols, calls, outline);
        return new ParsedSourceFile(relativePath, ns, symbols, calls, outline);
    }

    private static void WalkMembers(
        SyntaxList<MemberDeclarationSyntax> members,
        string container,
        string relativePath,
        int depth,
        List<CodeSymbolNode> symbols,
        List<CodeCallerNode> calls,
        List<CodeOutlineMember> outline)
    {
        foreach (var member in members)
        {
            if (member is BaseNamespaceDeclarationSyntax ns)
            {
                WalkMembers(ns.Members, ns.Name.ToString(), relativePath, depth, symbols, calls, outline);
                continue;
            }

            if (member is BaseTypeDeclarationSyntax typeDecl)
            {
                VisitType(typeDecl, container, relativePath, depth, symbols, calls, outline);
                continue;
            }

            VisitLeafMember(member, container, relativePath, depth, symbols, calls, outline);
        }
    }

    private static void VisitType(
        BaseTypeDeclarationSyntax typeDecl,
        string container,
        string relativePath,
        int depth,
        List<CodeSymbolNode> symbols,
        List<CodeCallerNode> calls,
        List<CodeOutlineMember> outline)
    {
        var kind = GetTypeKind(typeDecl);
        var sig = HeaderLine(typeDecl);
        var (start, end) = LineSpan(typeDecl);
        symbols.Add(new CodeSymbolNode(typeDecl.Identifier.Text, kind, container, sig, relativePath, start, end));
        outline.Add(new CodeOutlineMember(typeDecl.Identifier.Text, kind, sig, start, end, depth));
        if (typeDecl is TypeDeclarationSyntax td)
        {
            var nextContainer = string.IsNullOrEmpty(container) ? typeDecl.Identifier.Text : $"{container}.{typeDecl.Identifier.Text}";
            WalkMembers(td.Members, nextContainer, relativePath, depth + 1, symbols, calls, outline);
        }
    }

    private static void VisitLeafMember(
        MemberDeclarationSyntax member,
        string container,
        string relativePath,
        int depth,
        List<CodeSymbolNode> symbols,
        List<CodeCallerNode> calls,
        List<CodeOutlineMember> outline)
    {
        var (name, kind) = ResolveMemberNameAndKind(member);
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var sig = HeaderLine(member);
        var (start, end) = LineSpan(member);
        symbols.Add(new CodeSymbolNode(name, kind, container, sig, relativePath, start, end));
        outline.Add(new CodeOutlineMember(name, kind, sig, start, end, depth));
        var typePrefix = container.Split('.').LastOrDefault() ?? string.Empty;
        var callerName = string.IsNullOrEmpty(typePrefix) ? name : $"{typePrefix}.{name}";
        CollectCalls(member, callerName, kind, sig, relativePath, calls);
    }

    private static void CollectCalls(
        SyntaxNode body,
        string callerSymbol,
        string callerKind,
        string callerSig,
        string relativePath,
        List<CodeCallerNode> calls)
    {
        foreach (var inv in body.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var line = inv.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            calls.Add(new CodeCallerNode(callerSymbol, callerKind, callerSig, inv.Expression.ToString(), relativePath, line));
        }
    }

    private static string GetTypeKind(BaseTypeDeclarationSyntax typeDecl) => typeDecl switch
    {
        InterfaceDeclarationSyntax => "interface",
        RecordDeclarationSyntax r when r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) => "record struct",
        RecordDeclarationSyntax => "record",
        StructDeclarationSyntax => "struct",
        EnumDeclarationSyntax => "enum",
        _ => "class",
    };

    private static (string Name, string Kind) ResolveMemberNameAndKind(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => (m.Identifier.Text, "method"),
        ConstructorDeclarationSyntax c => (c.Identifier.Text, "constructor"),
        PropertyDeclarationSyntax p => (p.Identifier.Text, "property"),
        IndexerDeclarationSyntax => ("this[]", "indexer"),
        EventDeclarationSyntax e => (e.Identifier.Text, "event"),
        EventFieldDeclarationSyntax ef => (ef.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? string.Empty, "event"),
        FieldDeclarationSyntax f => (f.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? string.Empty,
            f.Modifiers.Any(SyntaxKind.ConstKeyword) ? "const" : "field"),
        _ => (string.Empty, string.Empty),
    };

    private static string HeaderLine(SyntaxNode node)
        => node.ToString().Split(['\r', '\n', '{'], 2)[0].Trim();

    private static (int Start, int End) LineSpan(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1);
    }
}
