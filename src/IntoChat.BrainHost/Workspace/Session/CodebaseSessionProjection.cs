using System.Globalization;
using IntoChat.Jobs;
using IntoChat.UI;
using IntoChat.Modules.AI;
using IntoChat.Modules.Apps.Session;

namespace IntoChat.Modules.Workspace.Session;

internal static class CodebaseSessionProjection
{
    public const int MaxTreeNodes = 400;

    public static CodebaseTaskItem ToItem(Job snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var phase = snapshot.Status == JobStatus.WaitingInput ? "blocked" : NormalizePhase(snapshot.Status.ToString());
        return new CodebaseTaskItem(
            snapshot.Id, snapshot.Title, snapshot.Owner, snapshot.Id,
            phase, snapshot.DoneSteps, snapshot.TotalSteps,
            snapshot.Error, snapshot.Prompt, string.Empty);
    }

    public static string NormalizePhase(string? phase)
        => (phase ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "running" or "blocked" or "completed" or "failed" or "cancelled" => phase!.Trim().ToLowerInvariant(),
            _ => "queued",
        };

    public static string TaskColumn(CodebaseTaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Phase switch { "running" => "active", "blocked" => "blocked", _ => "done" };
    }

    public static string TaskStatusLabel(CodebaseTaskItem task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Phase switch
        {
            "running" => "Running",
            "blocked" => "Needs you",
            "completed" => "Completed",
            "failed" => "Failed",
            "cancelled" => "Cancelled",
            _ => "Queued",
        };
    }

    public static CodebaseTaskItem[] Sorted(CodebaseTaskItem[] tasks)
        => [.. tasks.OrderBy(static t => t.IsTerminal ? 1 : 0).ThenBy(static t => t.Phase is "blocked" ? 0 : 1).ThenBy(static t => t.Title, StringComparer.Ordinal)];

    public static string Excerpt(string text, int maxChars = 400)
    {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }
        var trimmed = text.Trim();
        return trimmed.Length <= maxChars ? trimmed : trimmed[..maxChars].TrimEnd() + "…";
    }

    public static TreeItem[] TreeFromRepository(string repository, string[] relativeFiles, out string[] visible)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal) { string.Empty };
        var items = new List<TreeItem> { new("repo", ShortName(repository), null, "folder", IsFolder: true) };
        var shown = new List<string>();
        foreach (var file in relativeFiles.Where(static f => !string.IsNullOrWhiteSpace(f))
            .Select(static f => f.Trim().Replace('\\', '/').TrimStart('/')).Where(static f => f.Length > 0)
            .Distinct(StringComparer.Ordinal).OrderBy(static f => f, StringComparer.Ordinal))
        {
            if (shown.Count >= MaxTreeNodes) { break; }
            var slash = file.LastIndexOf('/');
            var folder = slash < 0 ? string.Empty : file[..slash];
            AddFolder(folder, folders, items);
            items.Add(new TreeItem("file:" + file, file[(slash + 1)..], folder.Length == 0 ? "repo" : "folder:" + folder, "file", IsFolder: false));
            shown.Add(file);
        }
        visible = [.. shown];
        return [.. items];
    }

    private static void AddFolder(string path, HashSet<string> folders, List<TreeItem> items)
    {
        if (path.Length == 0 || !folders.Add(path)) { return; }
        var slash = path.LastIndexOf('/');
        var parent = slash <= 0 ? string.Empty : path[..slash];
        AddFolder(parent, folders, items);
        items.Add(new TreeItem("folder:" + path, path[(slash + 1)..], parent.Length == 0 ? "repo" : "folder:" + parent, "folder", IsFolder: true));
    }

    public static string ShortName(string repository)
    {
        var trimmed = (repository ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    public static string[] ExpandedFolderIds(string[] expandedPaths)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { "repo" };
        foreach (var path in expandedPaths)
        {
            var clean = (path ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
            while (clean.Length > 0)
            {
                set.Add("folder:" + clean);
                var slash = clean.LastIndexOf('/');
                clean = slash <= 0 ? string.Empty : clean[..slash];
            }
        }
        return [.. set];
    }

    public static string[] ExpandedPathsFromIds(string[]? nodeIds)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var id in nodeIds ?? [])
        {
            if (id.StartsWith("folder:", StringComparison.Ordinal)) { set.Add(id["folder:".Length..]); }
        }
        return [.. set];
    }

    public static IReadOnlyList<DiffFileEntry> FileDiff(string path, string[] lines, int? aroundLine)
    {
        var entries = new List<DiffLineEntry>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            entries.Add(new DiffLineEntry(DiffLineKind.Context, lines[i], i + 1, i + 1));
        }
        var header = aroundLine is { } line
            ? string.Create(CultureInfo.InvariantCulture, $"@@ {path}:{line} @@")
            : string.Create(CultureInfo.InvariantCulture, $"@@ {path} ({lines.Length} lines) @@");
        var hunks = entries.Count > 0 ? new List<DiffHunkEntry> { new(header, entries) } : [];
        return [new DiffFileEntry(path, DiffFileChangeKind.Modified, entries.Count, 0, hunks)];
    }

    public static string SelectedTreeNodeId(CodebaseSelection selection) => selection.TreeNodeId ?? "repo";

    public static bool IsWithin(string root, string candidate)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedCandidate = Path.GetFullPath(candidate);
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(normalizedRoot, normalizedCandidate, cmp) || normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, cmp);
    }

    public static string? ValidateRelativePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        var clean = raw.Trim().Replace('\\', '/').Trim('/');
        return clean.Length == 0 || clean.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(clean) || clean.Contains(':', StringComparison.Ordinal)
            ? null : clean;
    }
}
