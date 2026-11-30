using System.Security;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Log;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

// One candidate worktree as the Engineer specialist's file and Roslyn tools see it: every path resolves inside the worktree under
// the change policy (no traversal, no .git, no instruction files), writes stay inside the slice's owned paths and the policy's
// changed-file budget, and C# edits go through the AST-safe batch.
internal sealed class ConfinedWorkTreeSandbox
{
    private const int MaxListedFiles = 200;
    private const int MaxReadCharacters = 24_000;

    private readonly string _root;
    private readonly ChangePolicy _policy;
    private readonly IWorktreeRoslyn _roslyn;
    private readonly string[]? _sliceOwnedPaths;
    private readonly InoCodeOrchestrator? _batchOrchestrator;
    private readonly HashSet<string> _touched = new(StringComparer.Ordinal);

    public ConfinedWorkTreeSandbox(
        string treeRoot,
        ChangePolicy? policy = null,
        IWorktreeRoslyn? roslyn = null,
        string[]? sliceOwnedPaths = null,
        InoCodeOrchestrator? batchOrchestrator = null,
        IEnumerable<string>? alreadyTouched = null)
    {
        foreach (var touched in alreadyTouched ?? []) { _touched.Add(touched); }
        _root = Path.GetFullPath(treeRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _policy = policy ?? ChangePolicy.Default;
        _roslyn = roslyn ?? UnavailableWorktreeRoslyn.Instance;
        _sliceOwnedPaths = sliceOwnedPaths;
        _batchOrchestrator = batchOrchestrator;
    }

    public IReadOnlyList<string> TouchedFiles => [.. _touched.OrderBy(p => p, StringComparer.Ordinal)];

    internal async Task<string> ApplyRoslynBatchEditAsync(RoslynBatchEditArg[]? editsArg, CancellationToken ct)
    {
        if (editsArg is null)
        {
            return JsonSerializer.Serialize(new RoslynBatchErrorPayload(false, "roslyn_batch_edit requires an 'edits' array."), CatalogAotJsonContext.Relaxed.RoslynBatchErrorPayload);
        }

        var edits = new List<WorktreeCSharpEdit>(editsArg.Length);
        foreach (var item in editsArg)
        {
            if (string.IsNullOrWhiteSpace(item.Path))
            {
                throw new ArgumentException("Missing required string argument 'path'.");
            }

            edits.Add(BuildCSharpEdit(item.Kind, item.Path, item.TypeName, item.MemberName, item.NamespaceName, item.Source, item.TypeKind, item.BaseTypes));
        }

        var summary = await _batchOrchestrator!.ApplyAstEditsAsync(_root, edits, _sliceOwnedPaths, ct).ConfigureAwait(false);
        foreach (var touched in summary.TouchedFiles) { if (!string.IsNullOrWhiteSpace(touched)) { _touched.Add(touched); } }
        return JsonSerializer.Serialize(new RoslynBatchResultPayload(summary.Succeeded, summary.TouchedFiles, summary.Diagnostics, summary.Detail), CatalogAotJsonContext.Relaxed.RoslynBatchResultPayload);
    }

    internal async Task<string> InspectRoslynSymbolsAsync(string? filter, CancellationToken ct)
    {
        var symbols = await _roslyn.InspectSymbolsAsync(_root, filter, ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(new RoslynSymbolsPayload(true, symbols.Count, symbols), CatalogAotJsonContext.Relaxed.RoslynSymbolsPayload);
    }

    internal async Task<string> InspectRoslynDiagnosticsAsync(string? path, CancellationToken ct)
    {
        string[]? paths = null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            var (rel, _) = ResolveConfinedPath(path, requireWriteAllowed: false, allowDirectory: false);
            paths = [rel];
        }

        var diagnostics = await _roslyn.AnalyzeAsync(_root, paths, ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(new RoslynDiagnosticsPayload(true, diagnostics.Count, diagnostics), CatalogAotJsonContext.Relaxed.RoslynDiagnosticsPayload);
    }

    private static WorktreeCSharpEdit BuildCSharpEdit(
        string rawKind,
        string relativePath,
        string? typeName,
        string? memberName,
        string? namespaceName,
        string? source,
        string? typeKind,
        string? baseTypes)
    {
        if (string.IsNullOrWhiteSpace(rawKind)) { throw new ArgumentException("Missing required string argument 'kind'."); }
        var normalizedKind = rawKind.Trim().ToLowerInvariant();
        var kind = normalizedKind switch
        {
            "add_using" or "addusing" => WorktreeCSharpEditKind.AddUsing,
            "add_or_replace_member" or "addorreplacemember" or "replace_member" or "add_member" => WorktreeCSharpEditKind.AddOrReplaceMember,
            "remove_member" or "removemember" => WorktreeCSharpEditKind.RemoveMember,
            "create_type_file" or "createtypefile" => WorktreeCSharpEditKind.CreateTypeFile,
            _ => throw new ArgumentException($"Unsupported roslyn edit kind '{normalizedKind}'."),
        };

        return new WorktreeCSharpEdit(
            Kind: kind,
            RelativePath: relativePath,
            TypeName: typeName,
            MemberName: memberName,
            NamespaceName: namespaceName,
            Source: source,
            TypeKind: typeKind,
            BaseTypes: baseTypes);
    }

    public string ListFiles(string? relativeDir, string? filter, int maxItems = MaxListedFiles)
    {
        var startDir = string.IsNullOrWhiteSpace(relativeDir) ? _root : ResolveConfinedPath(relativeDir, requireWriteAllowed: false, allowDirectory: true).FullPath;
        if (!Directory.Exists(startDir)) { return $"Directory '{relativeDir}' does not exist."; }

        var results = new List<string>();
        foreach (var file in Directory.EnumerateFiles(startDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(_root, file).Replace('\\', '/');
            if (rel.Split('/').Any(static seg => seg.StartsWith('.') || seg is "bin" or "obj" or "artifacts" or "node_modules")) { continue; }
            if (!string.IsNullOrWhiteSpace(filter) && !rel.Contains(filter, StringComparison.OrdinalIgnoreCase)) { continue; }
            results.Add(rel);
            if (results.Count >= maxItems) { break; }
        }

        return results.Count == 0 ? "(no matching files)" : string.Join("\n", results.OrderBy(p => p, StringComparer.Ordinal));
    }

    public async Task<string> ReadFileAsync(string relativePath, CancellationToken ct)
    {
        var (rel, full) = ResolveConfinedPath(relativePath, requireWriteAllowed: false, allowDirectory: false);
        if (!File.Exists(full)) { return JsonSerializer.Serialize(new RoslynBatchErrorPayload(false, $"File '{rel}' does not exist."), CatalogAotJsonContext.Relaxed.RoslynBatchErrorPayload); }
        var text = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(false);
        return text.Length > MaxReadCharacters ? text[..MaxReadCharacters] + "\n... [truncated]" : text;
    }

    public async Task<string> ReplaceInFileAsync(string relativePath, string oldText, string newText, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(oldText)) { throw new ArgumentException("old_text must not be empty."); }
        var (rel, full) = ResolveConfinedPath(relativePath, requireWriteAllowed: true, allowDirectory: false);
        EnforceOwnedPath(rel);
        if (!File.Exists(full)) { throw new FileNotFoundException($"File '{rel}' does not exist."); }

        EnforceMaxTouchedBudget(rel);
        var content = await File.ReadAllTextAsync(full, Encoding.UTF8, ct).ConfigureAwait(false);
        var target = oldText;
        if (!content.Contains(target, StringComparison.Ordinal))
        {
            var crlfTarget = target.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
            if (content.Contains(crlfTarget, StringComparison.Ordinal))
            {
                target = crlfTarget;
                newText = newText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
            }
            else
            {
                throw new InvalidOperationException($"old_text was not found in '{rel}'. Call read_file first to verify exact text.");
            }
        }

        var idx = content.IndexOf(target, StringComparison.Ordinal);
        var updated = string.Concat(content.AsSpan(0, idx), newText, content.AsSpan(idx + target.Length));
        await File.WriteAllTextAsync(full, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
        _touched.Add(rel);
        return JsonSerializer.Serialize(new FileActionPayload(true, rel, "replaced"), CatalogAotJsonContext.Relaxed.FileActionPayload);
    }

    public async Task<string> WriteFileAsync(string relativePath, string content, CancellationToken ct)
    {
        var (rel, full) = ResolveConfinedPath(relativePath, requireWriteAllowed: true, allowDirectory: false);
        EnforceOwnedPath(rel);
        EnforceMaxTouchedBudget(rel);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
        _touched.Add(rel);
        return JsonSerializer.Serialize(new FileActionPayload(true, rel, "written"), CatalogAotJsonContext.Relaxed.FileActionPayload);
    }

    // A slice writes only inside its owned paths; with none named, the change policy alone confines the write.
    private void EnforceOwnedPath(string rel)
    {
        if (_sliceOwnedPaths is { Length: > 0 })
        {
            InoCodeOrchestrator.EnsureWithinSliceOwnership(rel, _sliceOwnedPaths);
        }
    }

    private void EnforceMaxTouchedBudget(string rel)
    {
        if (!_touched.Contains(rel) && _touched.Count >= _policy.MaxChangedFiles)
        {
            throw new SecurityException($"Maximum of {_policy.MaxChangedFiles} modified files reached for this run.");
        }
    }

    internal (string RelativePath, string FullPath) ResolveConfinedPath(string rawPath, bool requireWriteAllowed, bool allowDirectory)
        => _policy.ResolveConfinedPath(_root, rawPath, requireWriteAllowed, allowDirectory);
}
