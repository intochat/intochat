using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class WorkspaceEngine
{
    public async Task<CommitOutcome> CommitAsync(Func<Solution, CancellationToken, Task<Solution>> change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CommitCoreAsync(change, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task<bool> FoldAsync(string path, string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        if (Status.Phase != WorkspacePhase.Ready)
        {
            return false;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await FoldCoreAsync(path, text, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<CommitOutcome> CommitCoreAsync(Func<Solution, CancellationToken, Task<Solution>> change, CancellationToken cancellationToken)
    {
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var changed = await change(lease.Solution, cancellationToken).ConfigureAwait(false);
        var documents = ExtractChangedDocuments(lease.Solution, changed);
        var beforeTexts = await SnapshotBeforeTextsAsync(documents, cancellationToken).ConfigureAwait(false);
        if (!lease.Workspace.TryApplyChanges(changed))
        {
            throw new InvalidOperationException("The workspace changed while the change set was being checked. Check it again before committing.");
        }

        var written = await WriteChangedDocumentsAsync(documents, beforeTexts, cancellationToken).ConfigureAwait(false);
        return new CommitOutcome(written, Interlocked.Increment(ref _snapshotVersion));
    }

    private static (Document Document, string Path)[] ExtractChangedDocuments(Solution original, Solution changed)
    {
        var projectChanges = changed.GetChanges(original).GetProjectChanges().ToArray();
        if (projectChanges.Any(static pc => pc.GetAddedDocuments().Any() || pc.GetRemovedDocuments().Any()))
        {
            throw new InvalidOperationException("This change set adds or removes documents; phase 1 commits only edits to existing files.");
        }

        return
        [
            .. projectChanges
                .SelectMany(project => project.GetChangedDocuments().Select(id => changed.GetDocument(id)!))
                .OrderBy(static document => document.FilePath, StringComparer.Ordinal)
                .Select(document => (document, document.FilePath ?? throw new InvalidOperationException($"Document '{document.Name}' has no file path to write to."))),
        ];
    }

    private static async Task<string?[]> SnapshotBeforeTextsAsync((Document Document, string Path)[] documents, CancellationToken ct)
    {
        var beforeTexts = new string?[documents.Length];
        for (var i = 0; i < documents.Length; i++)
        {
            var path = documents[i].Path;
            beforeTexts[i] = File.Exists(path) ? await File.ReadAllTextAsync(path, ct).ConfigureAwait(false) : null;
        }

        return beforeTexts;
    }

    private static async Task<List<string>> WriteChangedDocumentsAsync(
        (Document Document, string Path)[] documents,
        string?[] beforeTexts,
        CancellationToken ct)
    {
        var written = new List<string>();
        for (var i = 0; i < documents.Length; i++)
        {
            var (document, path) = documents[i];
            var text = await document.GetTextAsync(ct).ConfigureAwait(false);
            var content = text.ToString();
            if (string.Equals(beforeTexts[i], content, StringComparison.Ordinal))
            {
                continue;
            }

            if (!File.Exists(path) || !string.Equals(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), content, StringComparison.Ordinal))
            {
                var encoding = text.Encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                await File.WriteAllTextAsync(path, content, encoding, ct).ConfigureAwait(false);
            }

            written.Add(path);
        }

        return written;
    }

    private async Task<bool> FoldCoreAsync(string path, string text, CancellationToken cancellationToken)
    {
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var ids = ResolveDocumentIds(lease.Solution, path);
        if (ids.IsEmpty)
        {
            return false;
        }

        var changed = await ApplyFoldTextAsync(lease.Solution, ids, text, cancellationToken).ConfigureAwait(false);
        if (ReferenceEquals(changed, lease.Solution) || !lease.Workspace.TryApplyChanges(changed))
        {
            return false;
        }

        _ = Interlocked.Increment(ref _snapshotVersion);
        return true;
    }

    private static System.Collections.Immutable.ImmutableArray<DocumentId> ResolveDocumentIds(Solution solution, string path)
    {
        var ids = solution.GetDocumentIdsWithFilePath(path);
        return ids.IsDefaultOrEmpty ? solution.GetDocumentIdsWithFilePath(path.Replace('/', Path.DirectorySeparatorChar)) : ids;
    }

    private static async Task<Solution> ApplyFoldTextAsync(
        Solution solution,
        System.Collections.Immutable.ImmutableArray<DocumentId> ids,
        string text,
        CancellationToken ct)
    {
        var changed = solution;
        foreach (var id in ids)
        {
            var current = await changed.GetDocument(id)!.GetTextAsync(ct).ConfigureAwait(false);
            if (!string.Equals(current.ToString(), text, StringComparison.Ordinal))
            {
                changed = changed.WithDocumentText(id, SourceText.From(text));
            }
        }

        return changed;
    }
}
