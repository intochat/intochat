using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

/// <summary>
/// Shared syntax-level C# AST editing primitives used by worktree and DevBox Roslyn engines.
/// </summary>
internal static class CSharpAstEditor
{
    public static string CreateTypeFile(
        CSharpParseOptions parseOptions,
        string? namespaceName,
        string? typeKind,
        string? typeName,
        string? baseTypes,
        string? bodyMembersSource,
        string? usingCsv)
    {
        var nsName = RequireNonBlank(namespaceName, nameof(namespaceName));
        var cleanTypeName = RequireNonBlank(typeName, nameof(typeName));
        if (!SyntaxFacts.IsValidIdentifier(cleanTypeName))
        {
            throw new ArgumentException($"'{cleanTypeName}' is not a valid C# type identifier.");
        }

        var typeDecl = BuildTypeDeclaration(parseOptions, typeKind ?? "class", cleanTypeName, baseTypes, bodyMembersSource);
        var nsDecl = SyntaxFactory.FileScopedNamespaceDeclaration(SyntaxFactory.ParseName(nsName))
            .AddMembers(typeDecl);
        var unit = SyntaxFactory.CompilationUnit().AddMembers(nsDecl);
        if (!string.IsNullOrWhiteSpace(usingCsv))
        {
            foreach (var u in usingCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                unit = unit.AddUsings(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(u)));
            }
        }

        return FormatCleanCSharp(unit);
    }

    public static string AddUsing(
        CSharpParseOptions parseOptions,
        string relPath,
        string currentSource,
        bool fileExists,
        string? namespaceName)
    {
        if (!fileExists)
        {
            throw new InvalidOperationException($"C# file '{relPath}' does not exist.");
        }

        var nsName = RequireNonBlank(namespaceName, nameof(namespaceName));
        var root = ParseCompilationUnit(parseOptions, currentSource, relPath);
        if (root.Usings.Any(u => string.Equals(u.Name?.ToString(), nsName, StringComparison.Ordinal)))
        {
            return currentSource;
        }

        var updatedUsings = root.Usings
            .Append(SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(nsName)))
            .OrderBy(static u => u.Name?.ToString(), StringComparer.Ordinal)
            .ToArray();
        return FormatCleanCSharp(root.WithUsings(SyntaxFactory.List(updatedUsings)));
    }

    public static string AddOrReplaceMember(
        CSharpParseOptions parseOptions,
        string relPath,
        string currentSource,
        bool fileExists,
        string? typeName,
        string? memberName,
        string? source)
    {
        if (!fileExists)
        {
            throw new InvalidOperationException($"C# file '{relPath}' does not exist.");
        }

        var cleanTypeName = RequireNonBlank(typeName, nameof(typeName));
        var memberSource = RequireNonBlank(source, nameof(source));
        var root = ParseCompilationUnit(parseOptions, currentSource, relPath);
        var targetType = root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .FirstOrDefault(t => string.Equals(t.Identifier.Text, cleanTypeName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Type '{cleanTypeName}' was not found in '{relPath}'.");

        var parsedMember = ParseMemberCleanly(parseOptions, memberSource);
        var memberId = memberName ?? TryGetMemberIdentifier(parsedMember);
        var existing = memberId is null
            ? null
            : targetType.Members.FirstOrDefault(m => string.Equals(TryGetMemberIdentifier(m), memberId, StringComparison.Ordinal));

        if (targetType is RecordDeclarationSyntax rec && rec.OpenBraceToken.IsKind(SyntaxKind.None))
        {
            var opened = rec
                .WithSemicolonToken(default)
                .WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
                .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken))
                .AddMembers(parsedMember);
            return FormatCleanCSharp(root.ReplaceNode(targetType, opened));
        }

        var nextType = existing is not null
            ? targetType.ReplaceNode(existing, parsedMember)
            : targetType.AddMembers(parsedMember);
        return FormatCleanCSharp(root.ReplaceNode(targetType, nextType));
    }

    public static string RemoveMember(
        CSharpParseOptions parseOptions,
        string relPath,
        string currentSource,
        bool fileExists,
        string? typeName,
        string? memberName)
    {
        if (!fileExists)
        {
            throw new InvalidOperationException($"C# file '{relPath}' does not exist.");
        }

        var cleanTypeName = RequireNonBlank(typeName, nameof(typeName));
        var cleanMemberName = RequireNonBlank(memberName, nameof(memberName));
        var root = ParseCompilationUnit(parseOptions, currentSource, relPath);
        var targetType = root.DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .FirstOrDefault(t => string.Equals(t.Identifier.Text, cleanTypeName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Type '{cleanTypeName}' was not found in '{relPath}'.");

        var existing = targetType.Members.FirstOrDefault(m => string.Equals(TryGetMemberIdentifier(m), cleanMemberName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Member '{cleanMemberName}' was not found on '{cleanTypeName}' in '{relPath}'.");

        var nextType = targetType.RemoveNode(existing, SyntaxRemoveOptions.KeepNoTrivia)!;
        return FormatCleanCSharp(root.ReplaceNode(targetType, nextType));
    }

    public static TypeDeclarationSyntax BuildTypeDeclaration(
        CSharpParseOptions parseOptions,
        string typeKind,
        string typeName,
        string? baseTypes,
        string? bodyMembersSource)
    {
        var id = SyntaxFactory.Identifier(typeName);
        var pub = SyntaxFactory.Token(SyntaxKind.PublicKeyword);
        TypeDeclarationSyntax decl = typeKind.Trim().ToLowerInvariant() switch
        {
            "interface" => SyntaxFactory.InterfaceDeclaration(id).AddModifiers(pub),
            "record" => SyntaxFactory.RecordDeclaration(SyntaxFactory.Token(SyntaxKind.RecordKeyword), id)
                .AddModifiers(pub, SyntaxFactory.Token(SyntaxKind.SealedKeyword))
                .WithOpenBraceToken(SyntaxFactory.Token(SyntaxKind.OpenBraceToken))
                .WithCloseBraceToken(SyntaxFactory.Token(SyntaxKind.CloseBraceToken)),
            "struct" => SyntaxFactory.StructDeclaration(id).AddModifiers(pub, SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword)),
            _ => SyntaxFactory.ClassDeclaration(id).AddModifiers(pub, SyntaxFactory.Token(SyntaxKind.SealedKeyword)),
        };

        if (!string.IsNullOrWhiteSpace(baseTypes))
        {
            var list = SyntaxFactory.BaseList(
                SyntaxFactory.SeparatedList<BaseTypeSyntax>(
                    baseTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(static b => SyntaxFactory.SimpleBaseType(SyntaxFactory.ParseTypeName(b)))));
            decl = decl switch
            {
                ClassDeclarationSyntax c => c.WithBaseList(list),
                InterfaceDeclarationSyntax i => i.WithBaseList(list),
                RecordDeclarationSyntax r => r.WithBaseList(list),
                StructDeclarationSyntax s => s.WithBaseList(list),
                _ => decl,
            };
        }

        if (!string.IsNullOrWhiteSpace(bodyMembersSource))
        {
            var wrapped = CSharpSyntaxTree.ParseText($"class _Holder_ {{\n{bodyMembersSource}\n}}", parseOptions)
                .GetCompilationUnitRoot();
            var holder = wrapped.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
            if (holder is not null && holder.Members.Count > 0)
            {
                decl = decl.AddMembers([.. holder.Members]);
            }
        }

        return decl;
    }

    public static CompilationUnitSyntax ParseCompilationUnit(CSharpParseOptions parseOptions, string source, string relPath)
        => CSharpSyntaxTree.ParseText(source, parseOptions, path: relPath).GetCompilationUnitRoot();

    public static MemberDeclarationSyntax ParseMemberCleanly(CSharpParseOptions parseOptions, string source)
    {
        var member = SyntaxFactory.ParseMemberDeclaration(source, 0, parseOptions);
        if (member is null || member.ContainsDiagnostics)
        {
            throw new InvalidOperationException("Member source is not a syntactically valid C# member declaration.");
        }

        return member.WithAdditionalAnnotations(Formatter.Annotation);
    }

    public static string? TryGetMemberIdentifier(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        PropertyDeclarationSyntax p => p.Identifier.Text,
        FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
        EventFieldDeclarationSyntax ef => ef.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
        EventDeclarationSyntax e => e.Identifier.Text,
        BaseTypeDeclarationSyntax t => t.Identifier.Text,
        _ => null,
    };

    public static string FormatCleanCSharp(SyntaxNode node)
    {
        using var adhoc = new AdhocWorkspace();
#pragma warning disable RS0030
        var formatted = Formatter.Format(node.NormalizeWhitespace(), adhoc);
#pragma warning restore RS0030
        var raw = formatted.ToFullString().Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = raw.Split('\n').Select(static line => line.TrimEnd(' ', '\t'));
        return string.Join('\n', lines).TrimEnd('\n') + "\n";
    }

    public static string RequireNonBlank(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"'{paramName}' is required and cannot be blank.", paramName);
        }

        return value.Trim();
    }
}
