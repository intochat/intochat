using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps.Session;

namespace IntoChat.OS.Apps.Codebase;

internal static class CodebaseTreeHelper
{
    private const int MaxTreeNodes = 400;

    public static string TaskColumn(CodebaseTaskItem task)
        => task.Phase switch { "running" => "active", "blocked" => "blocked", _ => "done" };

    public static string TaskStatusLabel(CodebaseTaskItem task) => task.Phase switch
    {
        "running" => "Running",
        "blocked" => "Needs you",
        "completed" => "Completed",
        "failed" => "Failed",
        "cancelled" => "Cancelled",
        _ => "Queued",
    };

    public static string SelectedTreeNodeId(CodebaseSelection selection) => selection.TreeNodeId ?? "repo";

    public static TreeItem[] TreeFromRepository(string repository, string[] relativeFiles)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal) { string.Empty };
        var items = new List<TreeItem> { new("repo", ShortName(repository), null, "folder", IsFolder: true) };
        var count = 0;
        var ordered = relativeFiles
            .Where(static f => !string.IsNullOrWhiteSpace(f))
            .Select(static f => f.Trim().Replace('\\', '/').TrimStart('/'))
            .Where(static f => f.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static f => f, StringComparer.Ordinal);
        foreach (var file in ordered)
        {
            if (count >= MaxTreeNodes) { break; }
            var slash = file.LastIndexOf('/');
            var folder = slash < 0 ? string.Empty : file[..slash];
            AddFolder(folder, folders, items);
            items.Add(new TreeItem("file:" + file, file[(slash + 1)..], folder.Length == 0 ? "repo" : "folder:" + folder, "file", IsFolder: false));
            count++;
        }

        return [.. items];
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

    public static string DescribeSelectionText(CodebaseSelection selection)
    {
        var where = selection.Path ?? "";
        if (selection.Line is { } line) { where += ":" + line.ToString(CultureInfo.InvariantCulture); }
        return string.IsNullOrWhiteSpace(selection.Symbol) ? where : $"{where} ({selection.Symbol})";
    }

    public static string InferCodeLanguage(string? path) => path switch
    {
        null or "" => "text",
        _ when path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) => "csharp",
        _ when path.EndsWith(".feature", StringComparison.OrdinalIgnoreCase) => "gherkin",
        _ when path.EndsWith(".dart", StringComparison.OrdinalIgnoreCase) => "dart",
        _ when path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) => "json",
        _ when path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) => "markdown",
        _ => "text",
    };

    private static void AddFolder(string path, HashSet<string> folders, List<TreeItem> items)
    {
        if (path.Length == 0 || !folders.Add(path)) { return; }
        var slash = path.LastIndexOf('/');
        var parent = slash <= 0 ? string.Empty : path[..slash];
        AddFolder(parent, folders, items);
        items.Add(new TreeItem("folder:" + path, path[(slash + 1)..], parent.Length == 0 ? "repo" : "folder:" + parent, "folder", IsFolder: true));
    }

    private static string ShortName(string repository)
    {
        var trimmed = (repository ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }
}
