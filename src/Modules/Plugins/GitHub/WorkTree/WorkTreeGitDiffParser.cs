using System.Security;
using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal static class WorkTreeGitDiffParser
{
    public static void LockDotGitPointer(string dotGitFile, FileAttributes currentAttributes)
    {
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(dotGitFile, currentAttributes | FileAttributes.ReadOnly);
        }
        else
        {
            File.SetUnixFileMode(dotGitFile, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
    }

    public static void VerifyIndexModes(string lsFilesStageZ)
    {
        foreach (var entry in lsFilesStageZ.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var space = entry.IndexOf(' ', StringComparison.Ordinal);
            if (space <= 0) { continue; }
            var mode = entry[..space];
            if (mode is "120000") { throw new SecurityException($"Path gate rejected staged symlink entry ('{entry}')."); }
            if (mode is "160000") { throw new SecurityException($"Path gate rejected staged submodule/gitlink entry ('{entry}')."); }
            if (mode is not ("100644" or "100755")) { throw new SecurityException($"Path gate rejected unexpected git index mode '{mode}' ('{entry}')."); }
        }
    }

    public static string ParseRealGitDirPath(string treePath, byte[] pointerBytes)
    {
        var text = Encoding.UTF8.GetString(pointerBytes).Trim();
        const string prefix = "gitdir:";
        if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityException($"Invalid .git pointer file format in '{treePath}'.");
        }

        var rawTarget = text[prefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(rawTarget))
        {
            throw new SecurityException($"Empty gitdir target in '{treePath}/.git'.");
        }

        var fullGitDir = Path.GetFullPath(Path.IsPathRooted(rawTarget) ? rawTarget : Path.Combine(treePath, rawTarget));
        if (!Directory.Exists(fullGitDir))
        {
            throw new SecurityException($"Resolved worktree gitdir '{fullGitDir}' does not exist.");
        }

        return fullGitDir;
    }

    public static IReadOnlyList<string> ParsePorcelainZPaths(string porcelainZOutput)
    {
        if (string.IsNullOrEmpty(porcelainZOutput)) { return []; }
        var entries = porcelainZOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var paths = new List<string>(entries.Length);
        foreach (var entry in entries)
        {
            if (entry.Length < 4 || entry[2] != ' ')
            {
                throw new SecurityException($"Unexpected git status entry format: '{entry}'.");
            }
            if (entry[..2].Contains('U', StringComparison.Ordinal))
            {
                throw new SecurityException($"Unmerged conflict entry rejected: '{entry}'.");
            }
            paths.Add(entry[3..].Replace('\\', '/').Trim());
        }
        return paths;
    }

    public static bool TryParseLsRemoteSha(string lsRemoteOutput, string targetRef, out CommitSha sha)
    {
        sha = null!;
        foreach (var line in lsRemoteOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tab = line.IndexOf('\t');
            if (tab <= 0) { continue; }
            if (string.Equals(line[(tab + 1)..].Trim(), targetRef, StringComparison.Ordinal)
                && CommitSha.TryParse(line[..tab], out var parsed))
            {
                sha = parsed!;
                return true;
            }
        }
        return false;
    }

    public static string? TryExtractExistingPrUrl(string jsonOutput)
    {
        if (string.IsNullOrWhiteSpace(jsonOutput)) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(jsonOutput);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return null; }
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("url", out var urlProp)
                    && urlProp.ValueKind == JsonValueKind.String && urlProp.GetString() is { Length: > 0 } url
                    && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    return url;
                }
            }
        }
        catch (JsonException) { return null; }
        return null;
    }

    public static bool IsLocalFilesystemRemote(string? remoteUrl)
    {
        if (string.IsNullOrWhiteSpace(remoteUrl)) { return false; }
        var u = remoteUrl.Trim();
        if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return u.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(u) || Directory.Exists(u);
    }

    public static bool PathsEqual(string a, string b)
        => string.Equals(
            Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
