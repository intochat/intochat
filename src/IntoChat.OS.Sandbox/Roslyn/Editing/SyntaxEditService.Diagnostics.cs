using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class SyntaxEditService
{
    private static CSharpParseOptions GetParseOptions(Document doc)
        => doc.Project.ParseOptions as CSharpParseOptions ?? CSharpParseOptions.Default;

    private static async Task<(Document Doc, SyntaxNode Syntax)> ResolveDeclarationAsync(Solution solution, string? symbolId, CancellationToken ct)
    {
        var id = CSharpAstEditor.RequireNonBlank(symbolId, nameof(symbolId));
        var symbol = await SymbolQueryService.ResolveSymbolOrThrowAsync(solution, id, ct).ConfigureAwait(false);
        var syntaxRef = symbol.DeclaringSyntaxReferences.FirstOrDefault()
            ?? throw new InvalidOperationException($"Symbol '{id}' has no syntax declaration.");
        var node = await syntaxRef.GetSyntaxAsync(ct).ConfigureAwait(false);
        var doc = solution.GetDocument(node.SyntaxTree)
            ?? throw new InvalidOperationException($"Declaration tree for '{id}' is not a document.");
        return (doc, node);
    }

    private async Task<Solution> ApplyCodeFixAsync(Solution solution, EditRequest edit, CancellationToken ct)
    {
        var doc = SymbolQueryService.FindDocumentOrThrow(solution, edit.Path ?? throw new ArgumentException("Path is required."));
        var diagnosticId = CSharpAstEditor.RequireNonBlank(edit.DiagnosticId, nameof(edit.DiagnosticId));
        var diagnostic = await FindDiagnosticAsync(doc, diagnosticId, edit.StartLine, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Diagnostic '{diagnosticId}' was not found in '{edit.Path}'.");
        var action = await FindCodeFixActionAsync(doc, diagnostic, edit.FixTitle, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No code fix action found for '{diagnosticId}'.");
        var operations = await action.GetOperationsAsync(ct).ConfigureAwait(false);
        var apply = operations.OfType<ApplyChangesOperation>().FirstOrDefault()
            ?? throw new InvalidOperationException($"Code fix '{action.Title}' produced no solution changes.");
        return apply.ChangedSolution;
    }

    private static async Task<Diagnostic?> FindDiagnosticAsync(Document doc, string diagnosticId, int? startLine, CancellationToken ct)
    {
        var semantic = await doc.GetSemanticModelAsync(ct).ConfigureAwait(false);
        if (semantic is null)
        {
            return null;
        }

        return semantic.GetDiagnostics(cancellationToken: ct)
            .FirstOrDefault(d => string.Equals(d.Id, diagnosticId, StringComparison.OrdinalIgnoreCase)
                && (startLine is null || d.Location.GetLineSpan().StartLinePosition.Line + 1 == startLine.Value));
    }

    private async Task<CodeAction?> FindCodeFixActionAsync(Document doc, Diagnostic diagnostic, string? fixTitle, CancellationToken ct)
    {
        var candidates = new List<CodeAction>();
        foreach (var provider in fixes.For(diagnostic.Id))
        {
            try
            {
                var context = new CodeFixContext(doc, diagnostic, (action, _) => candidates.Add(action), ct);
                await provider.RegisterCodeFixesAsync(context).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Skipping code fixer {Fixer}.", provider.GetType().Name);
            }
        }

        return string.IsNullOrWhiteSpace(fixTitle)
            ? candidates.FirstOrDefault()
            : candidates.FirstOrDefault(a => a.Title.Contains(fixTitle, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IReadOnlyList<DiagnosticHit>> CollectChangedDiagnosticsAsync(Solution original, Solution edited, CancellationToken ct)
    {
        var changedDocIds = edited.GetChanges(original).GetProjectChanges()
            .SelectMany(static pc => pc.GetChangedDocuments())
            .ToHashSet();
        var hits = new List<DiagnosticHit>();
        foreach (var docId in changedDocIds)
        {
            var doc = edited.GetDocument(docId);
            var semantic = doc is not null ? await doc.GetSemanticModelAsync(ct).ConfigureAwait(false) : null;
            if (semantic is null)
            {
                continue;
            }

            foreach (var d in semantic.GetDiagnostics(cancellationToken: ct).Where(static d => d.Severity >= DiagnosticSeverity.Warning))
            {
                var span = d.Location.GetLineSpan();
                hits.Add(new DiagnosticHit(d.Id, d.Severity.ToString(), d.GetMessage(), span.Path, span.StartLinePosition.Line + 1));
            }
        }

        return hits;
    }

    private static async Task<string> BuildSolutionDiffAsync(Solution original, Solution edited, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var pc in edited.GetChanges(original).GetProjectChanges())
        {
            foreach (var docId in pc.GetChangedDocuments())
            {
                var oldDoc = original.GetDocument(docId);
                var newDoc = edited.GetDocument(docId);
                if (oldDoc is null || newDoc is null)
                {
                    continue;
                }

                var oldText = (await oldDoc.GetTextAsync(ct).ConfigureAwait(false)).ToString();
                var newText = (await newDoc.GetTextAsync(ct).ConfigureAwait(false)).ToString();
                AppendFileDiff(sb, newDoc.FilePath ?? newDoc.Name, oldText, newText);
            }
        }

        return sb.ToString();
    }

    private static void AppendFileDiff(StringBuilder sb, string path, string before, string after)
    {
        if (string.Equals(before, after, StringComparison.Ordinal))
        {
            return;
        }

        sb.Append("--- a/").AppendLine(path);
        sb.Append("+++ b/").AppendLine(path);
        foreach (var line in before.Split('\n').Take(20))
        {
            sb.Append('-').AppendLine(line.TrimEnd('\r'));
        }

        foreach (var line in after.Split('\n').Take(20))
        {
            sb.Append('+').AppendLine(line.TrimEnd('\r'));
        }
    }
}
