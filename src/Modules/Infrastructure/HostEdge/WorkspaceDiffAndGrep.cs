using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal static class WorkspaceDiffAndGrep
{
    public static string BuildUnifiedDiff(string path, string original, string updated)
    {
        var oldLines = SplitLines(original);
        var newLines = SplitLines(updated);
        var prefix = 0;
        while (prefix < oldLines.Length && prefix < newLines.Length && string.Equals(oldLines[prefix], newLines[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldLines.Length - prefix
            && suffix < newLines.Length - prefix
            && string.Equals(oldLines[oldLines.Length - 1 - suffix], newLines[newLines.Length - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var sb = new StringBuilder();
        _ = sb.AppendLine($"--- a/{path}").AppendLine($"+++ b/{path}");
        var oldSpan = Math.Max(0, oldLines.Length - prefix - suffix);
        var newSpan = Math.Max(0, newLines.Length - prefix - suffix);
        _ = sb.AppendLine($"@@ -{prefix + 1},{oldSpan} +{prefix + 1},{newSpan} @@");
        AppendDiffSection(sb, '-', oldLines, prefix, oldSpan);
        AppendDiffSection(sb, '+', newLines, prefix, newSpan);
        return sb.ToString().TrimEnd();
    }

    public static async Task<WorkspaceGrepResult> GrepAsync(
        string targetPath,
        string pattern,
        string? glob,
        int maxMatches,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        var clamped = Math.Clamp(maxMatches, 1, 500);
        if (WorkspaceGlobMatcher.IsReparsePointOrLink(targetPath)
            || !HostEdgeStatePaths.TryResolveConfined(confinedRoots, targetPath, configuration, out var resolvedTarget))
        {
            return new WorkspaceGrepResult([], Truncated: false, Engine: "managed");
        }

        if (ExecutableLocator.TryResolve("rg", out var rgPath))
        {
            var rgResult = await TryRunRipgrepAsync(
                rgPath, resolvedTarget, pattern, glob, clamped, confinedRoots, configuration, cancellationToken).ConfigureAwait(false);
            if (rgResult is not null)
            {
                return rgResult;
            }
        }

        return GrepWithManagedFallback(resolvedTarget, pattern, glob, clamped, confinedRoots, configuration, cancellationToken);
    }

    private static async Task<WorkspaceGrepResult?> TryRunRipgrepAsync(
        string rgPath,
        string targetPath,
        string pattern,
        string? glob,
        int maxMatches,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        var args = new List<string> { "--no-heading", "--line-number", "--color", "never", "--max-count", maxMatches.ToString() };
        if (!string.IsNullOrWhiteSpace(glob))
        {
            args.Add("--glob");
            args.Add(glob);
        }

        args.Add(pattern);
        args.Add(targetPath);
        var result = await HostProcess.RunAsync(new HostProcessRequest(rgPath, args)
        {
            Timeout = TimeSpan.FromSeconds(15),
        }, cancellationToken).ConfigureAwait(false);
        return result.ExitCode <= 1
            ? ParseRipgrepOutput(result.Output, targetPath, maxMatches, confinedRoots, configuration)
            : null;
    }

    private static WorkspaceGrepResult ParseRipgrepOutput(
        string output,
        string targetPath,
        int maxMatches,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration)
    {
        var matches = new List<WorkspaceGrepMatch>();
        var singleFile = File.Exists(targetPath);
        foreach (var rawLine in SplitLines(output))
        {
            if (string.IsNullOrEmpty(rawLine)
                || !TryParseRipgrepLine(rawLine, singleFile ? targetPath : null, out var match)
                || WorkspaceGlobMatcher.IsReparsePointOrLink(match.Path)
                || !HostEdgeStatePaths.TryResolveConfined(confinedRoots, match.Path, configuration, out _))
            {
                continue;
            }
            matches.Add(match);
            if (matches.Count >= maxMatches) { return new WorkspaceGrepResult([.. matches], Truncated: true, Engine: "rg"); }
        }
        return new WorkspaceGrepResult([.. matches], Truncated: false, Engine: "rg");
    }

    private static bool TryParseRipgrepLine(string line, string? singleFilePath, out WorkspaceGrepMatch match)
    {
        match = default!;
        if (singleFilePath is not null)
        {
            var sep = line.IndexOf(':');
            if (sep > 0 && int.TryParse(line[..sep], out var lineNumber))
            {
                match = new WorkspaceGrepMatch(singleFilePath, lineNumber, line[(sep + 1)..]);
                return true;
            }
            return false;
        }

        var parts = ParsePathLineNumber(line);
        if (parts is null) { return false; }
        match = new WorkspaceGrepMatch(parts.Value.Path, parts.Value.LineNumber, parts.Value.Text);
        return true;
    }

    private static (string Path, int LineNumber, string Text)? ParsePathLineNumber(string line)
    {
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] != ':' || (i == 1 && OperatingSystem.IsWindows())) { continue; }
            var nextColon = line.IndexOf(':', i + 1);
            if (nextColon > i + 1 && int.TryParse(line[(i + 1)..nextColon], out var lineNumber))
            {
                return (line[..i], lineNumber, line[(nextColon + 1)..]);
            }
        }
        return null;
    }

    private static WorkspaceGrepResult GrepWithManagedFallback(
        string targetPath,
        string pattern,
        string? glob,
        int maxMatches,
        IReadOnlyList<string> confinedRoots,
        IConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var files = File.Exists(targetPath)
            ? [targetPath]
            : WorkspaceGlobMatcher.MatchFiles(targetPath, string.IsNullOrWhiteSpace(glob) ? "**/*" : glob, confinedRoots, configuration, limit: 1000);
        var matches = new List<WorkspaceGrepMatch>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ScanFileForMatches(file, regex, matches, maxMatches))
            {
                return new WorkspaceGrepResult([.. matches], Truncated: true, Engine: "managed");
            }
        }

        return new WorkspaceGrepResult([.. matches], Truncated: false, Engine: "managed");
    }

    private static bool ScanFileForMatches(string file, Regex regex, List<WorkspaceGrepMatch> matches, int maxMatches)
    {
        try
        {
            return !WorkspaceGlobMatcher.IsReparsePointOrLink(file)
                && BinaryInspectionHelper.TryInspectBinaryHeader(file, new FileInfo(file).Length) is null
                && CollectMatchingLines(file, regex, matches, maxMatches);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool CollectMatchingLines(string file, Regex regex, List<WorkspaceGrepMatch> matches, int maxMatches)
    {
        var lineNumber = 0;
        foreach (var line in File.ReadLines(file))
        {
            lineNumber++;
            if (!regex.IsMatch(line))
            {
                continue;
            }

            matches.Add(new WorkspaceGrepMatch(file, lineNumber, line));
            if (matches.Count >= maxMatches)
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendDiffSection(StringBuilder sb, char prefixChar, string[] lines, int start, int count)
    {
        var limit = Math.Min(count, 40);
        for (var i = 0; i < limit; i++)
        {
            _ = sb.Append(prefixChar).AppendLine(lines[start + i]);
        }

        if (count > limit)
        {
            _ = sb.AppendLine($"... ({count - limit} more line(s))");
        }
    }

    private static string[] SplitLines(string text)
        => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
}
