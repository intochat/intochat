using System.Globalization;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.UI.Controls;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.UI.Controls;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using IWorkspaceScreen = DigitalBrain.IScreen;

namespace IntoChat.OS.Modules.Workspace.Session;

/// <summary>
/// Projects the persisted <see cref="CodebaseSessionInfo"/> aggregate into the control props and the file list the screen draws.
/// Pure functions: no runtime, no storage, no view construction beyond plain data records.
/// </summary>
internal static class CodebaseSessionProjection
{
    public const int MaxTreeNodes = 400;

    public static CodebaseTaskItem ToItem(WorkSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var phase = NormalizePhase(snapshot.Phase);
        return new CodebaseTaskItem(
            snapshot.WorkId,
            snapshot.Title,
            snapshot.Owner,
            snapshot.Key,
            phase,
            snapshot.Done,
            snapshot.Total,
            snapshot.Error,
            snapshot.BlockedPrompt,
            snapshot.ConversationKey);
    }

    public static string NormalizePhase(string? phase)
    {
        var value = (phase ?? string.Empty).Trim().ToLowerInvariant();
        return value switch
        {
            "running" or "blocked" or "completed" or "failed" or "cancelled" => value,
            _ => "queued",
        };
    }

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
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<TreeItem> { new("repo", ShortName(repository), null, "folder", IsFolder: true) };
        folders.Add(string.Empty);

        void AddFolder(string path)
        {
            if (path.Length == 0 || !folders.Add(path)) { return; }
            var slash = path.LastIndexOf('/');
            var parent = slash <= 0 ? string.Empty : path[..slash];
            AddFolder(parent);
            items.Add(new TreeItem(
                "folder:" + path,
                path[(slash + 1)..],
                parent.Length == 0 ? "repo" : "folder:" + parent,
                "folder",
                IsFolder: true));
        }

        var count = 0;
        var shown = new List<string>();
        foreach (var file in relativeFiles
            .Where(static f => !string.IsNullOrWhiteSpace(f))
            .Select(static f => f.Trim().Replace('\\', '/').TrimStart('/'))
            .Where(static f => f.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static f => f, StringComparer.Ordinal))
        {
            if (count >= MaxTreeNodes) { break; }
            var slash = file.LastIndexOf('/');
            var folder = slash < 0 ? string.Empty : file[..slash];
            AddFolder(folder);
            items.Add(new TreeItem(
                "file:" + file,
                file[(slash + 1)..],
                folder.Length == 0 ? "repo" : "folder:" + folder,
                "file",
                IsFolder: false));
            shown.Add(file);
            count++;
        }

        visible = [.. shown];
        return [.. items];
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
            if (id.StartsWith("folder:", StringComparison.Ordinal))
            {
                set.Add(id["folder:".Length..]);
            }
        }
        return [.. set];
    }

    public static IReadOnlyList<DiffFileEntry> FileDiff(string path, string[] lines, int? aroundLine)
    {
        var hunks = new List<DiffHunkEntry>();
        var entries = new List<DiffLineEntry>();
        var added = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var number = i + 1;
            entries.Add(new DiffLineEntry(DiffLineKind.Context, lines[i], number, number));
            added++;
        }
        var header = aroundLine is { } line
            ? string.Create(CultureInfo.InvariantCulture, $"@@ {path}:{line} @@")
            : string.Create(CultureInfo.InvariantCulture, $"@@ {path} ({lines.Length} lines) @@");
        if (entries.Count > 0)
        {
            hunks.Add(new DiffHunkEntry(header, entries));
        }
        return [new DiffFileEntry(path, DiffFileChangeKind.Modified, added, 0, hunks)];
    }

    public static string SelectedTreeNodeId(CodebaseSelection selection) => selection.TreeNodeId ?? "repo";

    public static bool IsWithin(string root, string candidate)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedCandidate = Path.GetFullPath(candidate);
        return string.Equals(normalizedRoot, normalizedCandidate, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public static string? ValidateRelativePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        var clean = raw.Trim().Replace('\\', '/').Trim('/');
        if (clean.Length == 0 || clean.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(clean) || clean.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }
        return clean;
    }
}
