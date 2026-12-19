using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class SyntaxEditService(CodeFixCatalog fixes, ILogger<SyntaxEditService> logger)
{
    public async Task<EditCheck> CheckAsync(WorkspaceEngine workspace, IReadOnlyList<EditRequest> edits, CancellationToken ct)
    {
        return await workspace.QueryAsync(async (solution, token) =>
        {
            var (edited, failingEdit, detail) = await ApplyAllAsync(solution, edits, token).ConfigureAwait(false);
            if (failingEdit is not null)
            {
                return new EditCheck([], string.Empty, failingEdit, detail, HasErrors: true);
            }

            var diagnostics = await CollectChangedDiagnosticsAsync(solution, edited, token).ConfigureAwait(false);
            var diff = await BuildSolutionDiffAsync(solution, edited, token).ConfigureAwait(false);
            var hasErrors = diagnostics.Any(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
            return new EditCheck(diagnostics, diff, null, detail, hasErrors);
        }, ct).ConfigureAwait(false);
    }

    public async Task<EditCommit> CommitAsync(WorkspaceEngine workspace, IReadOnlyList<EditRequest> edits, CancellationToken ct)
    {
        IReadOnlyList<DiagnosticHit> diagnostics = [];
        var diff = string.Empty;
        try
        {
            var outcome = await workspace.CommitAsync(async (solution, token) =>
            {
                var (edited, failingEdit, detail) = await ApplyAllAsync(solution, edits, token).ConfigureAwait(false);
                if (failingEdit is not null)
                {
                    throw new InvalidOperationException(detail ?? $"Edit {failingEdit} failed.");
                }

                diagnostics = await CollectChangedDiagnosticsAsync(solution, edited, token).ConfigureAwait(false);
                diff = await BuildSolutionDiffAsync(solution, edited, token).ConfigureAwait(false);
                return edited;
            }, ct).ConfigureAwait(false);

            var hasErrors = diagnostics.Any(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
            return new EditCommit(diagnostics, diff, outcome.WrittenPaths, outcome.SnapshotVersion, null, hasErrors);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Commit edits failed.");
            return new EditCommit(diagnostics, diff, [], workspace.SnapshotVersion, ex.Message, HasErrors: true);
        }
    }

    private async Task<(Solution Solution, int? FailingEdit, string? Detail)> ApplyAllAsync(
        Solution original,
        IReadOnlyList<EditRequest> edits,
        CancellationToken ct)
    {
        var current = original;
        for (var i = 0; i < edits.Count; i++)
        {
            try
            {
                current = await ApplyOneAsync(current, edits[i], ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (original, i, ex.Message);
            }
        }

        return (current, null, null);
    }

    private Task<Solution> ApplyOneAsync(Solution solution, EditRequest edit, CancellationToken ct) => edit.Kind switch
    {
        EditKind.ReplaceMember => ReplaceMemberAsync(solution, edit, ct),
        EditKind.InsertMember => InsertMemberAsync(solution, edit, ct),
        EditKind.AddUsing => AddUsingAsync(solution, edit, ct),
        EditKind.ReplaceRange => ReplaceRangeAsync(solution, edit, ct),
        EditKind.Rename => RenameAsync(solution, edit, ct),
        EditKind.ApplyCodeFix => ApplyCodeFixAsync(solution, edit, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(edit), edit.Kind, "Unsupported edit kind."),
    };

    private static async Task<Solution> ReplaceMemberAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var (doc, syntaxNode) = await ResolveDeclarationAsync(solution, edit.SymbolId, ct).ConfigureAwait(false);
        var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Document has no syntax root.");
        var replacement = CSharpAstEditor.ParseMemberCleanly(GetParseOptions(doc), edit.Source ?? string.Empty);
        var updatedRoot = CSharpAstEditor.FormatCleanCSharp(root.ReplaceNode(syntaxNode, replacement));
        return doc.WithText(SourceText.From(updatedRoot)).Project.Solution;
    }

    private static async Task<Solution> InsertMemberAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var (doc, syntaxNode) = await ResolveDeclarationAsync(solution, edit.SymbolId, ct).ConfigureAwait(false);
        var root = await doc.GetSyntaxRootAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Document has no syntax root.");
        var member = CSharpAstEditor.ParseMemberCleanly(GetParseOptions(doc), edit.Source ?? string.Empty);
        var nextRoot = syntaxNode is TypeDeclarationSyntax typeDecl
            ? root.ReplaceNode(typeDecl, typeDecl.AddMembers(member))
            : root.InsertNodesAfter(syntaxNode, [member]);
        return doc.WithText(SourceText.From(CSharpAstEditor.FormatCleanCSharp(nextRoot))).Project.Solution;
    }

    private static async Task<Solution> AddUsingAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var doc = SymbolQueryService.FindDocumentOrThrow(solution, edit.Path ?? throw new ArgumentException("Path is required."));
        var text = await doc.GetTextAsync(ct).ConfigureAwait(false);
        var updated = CSharpAstEditor.AddUsing(GetParseOptions(doc), doc.FilePath ?? doc.Name, text.ToString(), fileExists: true, edit.Namespace);
        return doc.WithText(SourceText.From(updated)).Project.Solution;
    }

    private static async Task<Solution> ReplaceRangeAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var doc = SymbolQueryService.FindDocumentOrThrow(solution, edit.Path ?? throw new ArgumentException("Path is required."));
        var text = await doc.GetTextAsync(ct).ConfigureAwait(false);
        var startLine = Math.Max(1, edit.StartLine ?? 1);
        var endLine = Math.Clamp(edit.EndLine ?? startLine, startLine, Math.Max(startLine, text.Lines.Count));
        var startOffset = text.Lines[startLine - 1].Start;
        var endOffset = text.Lines[endLine - 1].EndIncludingLineBreak;
        var updated = text.WithChanges(new TextChange(TextSpan.FromBounds(startOffset, endOffset), edit.Source ?? string.Empty));
        return doc.WithText(updated).Project.Solution;
    }

    private static async Task<Solution> RenameAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var symbol = await SymbolQueryService.ResolveSymbolOrThrowAsync(solution, edit.SymbolId ?? throw new ArgumentException("SymbolId is required."), ct)
            .ConfigureAwait(false);
        var newName = CSharpAstEditor.RequireNonBlank(edit.NewName, nameof(edit.NewName));
        return await Renamer.RenameSymbolAsync(solution, symbol, default, newName, ct).ConfigureAwait(false);
    }
}
