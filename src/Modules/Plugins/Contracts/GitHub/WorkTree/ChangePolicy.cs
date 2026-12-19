using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Security;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

public sealed partial record ChangePolicy
{
    public const int DefaultMaxChangedFiles = 5;
    public const int OsMaxChangedFiles = 8;

    private static readonly string[] DefaultAllowedExtensions = [".cs", ".md", ".dart", ".txt", ".xaml", ".svg"];
    private static readonly string[] OsAllowedExtensions = [.. DefaultAllowedExtensions, ".csproj", ".json"];
    private static readonly string[] DefaultBlockedFileNames = ["claude.md", "agents.md", "skill.md", "copilot-instructions.md"];

    private static readonly SearchValues<char> DisallowedCommitChars = SearchValues.Create(
        "\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u000B\u000C\u000D\u000E\u000F"
        + "\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F"
        + "\u007F\u0080\u0081\u0082\u0083\u0084\u0085\u0086\u0087\u0088\u0089\u008A\u008B\u008C\u008D\u008E\u008F"
        + "\u0090\u0091\u0092\u0093\u0094\u0095\u0096\u0097\u0098\u0099\u009A\u009B\u009C\u009D\u009E\u009F"
        + "\u2028\u2029\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069");

    public static ChangePolicy Default { get; } = new();

    private static ChangePolicy OsProfile { get; } = new(
        maxChangedFiles: OsMaxChangedFiles,
        allowedExtensions: OsAllowedExtensions,
        blockedFileNames: DefaultBlockedFileNames);

    public static ChangePolicy ForRepository(string? repositoryId)
    {
        if (string.IsNullOrWhiteSpace(repositoryId)) { return Default; }
        var normalized = repositoryId.Trim();
        return string.Equals(normalized, "os", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "intochat/intochat", StringComparison.OrdinalIgnoreCase)
                ? OsProfile : Default;
    }

    public ChangePolicy(
        int maxChangedFiles = DefaultMaxChangedFiles,
        IEnumerable<string>? allowedExtensions = null,
        IEnumerable<string>? blockedFileNames = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxChangedFiles, 0);
        MaxChangedFiles = maxChangedFiles;
        AllowedExtensions = (allowedExtensions ?? DefaultAllowedExtensions)
            .Select(static e => e.Trim()).Where(static e => e.Length > 0)
            .Select(static e => e.StartsWith('.') ? e : "." + e)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        BlockedFileNames = (blockedFileNames ?? DefaultBlockedFileNames)
            .Select(static f => f.Trim()).Where(static f => f.Length > 0)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    public int MaxChangedFiles { get; }
    public FrozenSet<string> AllowedExtensions { get; }
    public FrozenSet<string> BlockedFileNames { get; }

    public string? Check(RepoPath path) => CheckAccess(path, requireWriteAllowed: true, allowDirectory: false);

    private string? CheckAccess(RepoPath path, bool requireWriteAllowed, bool allowDirectory)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Segments.Any(static s => s.StartsWith('.')))
        { return $"Path gate rejected dotfile or hidden directory path '{path.Value}'."; }
        if (!allowDirectory && BlockedFileNames.Contains(path.FileName))
        { return $"Path gate rejected agent instruction file '{path.Value}'."; }
        if (requireWriteAllowed && (string.IsNullOrEmpty(path.Extension) || !AllowedExtensions.Contains(path.Extension)))
        {
            var sorted = string.Join(", ", AllowedExtensions.Order(StringComparer.OrdinalIgnoreCase));
            return $"Path gate rejected disallowed file extension '{path.Extension}' on '{path.Value}'. Allowed: {sorted}.";
        }

        return null;
    }

    public string? Check(IReadOnlyList<RepoPath> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) { return "Coder produced zero file modifications in the worktree."; }
        if (paths.Count > MaxChangedFiles)
        { return $"Path gate rejected change: {paths.Count} files modified, exceeding the maximum of {MaxChangedFiles} files."; }
        return paths.Select(Check).FirstOrDefault(static r => r is not null);
    }

    public string? Check(ChangeSet changeSet)
    {
        ArgumentNullException.ThrowIfNull(changeSet);
        return Check(changeSet.ChangedFiles);
    }

    public string? CheckRawPath(string rawPath)
        => RepoPath.TryParse(rawPath, out var parsed)
            ? Check(parsed!) : $"Path gate rejected invalid or traversal path '{rawPath}'.";

    public (string RelativePath, string FullPath) ResolveConfinedPath(
        string treeRoot, string rawPath, bool requireWriteAllowed, bool allowDirectory = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        var normalizedRoot = PathConfinement.Normalize(treeRoot);
        if (allowDirectory && string.Equals(rawPath?.Trim(), ".", StringComparison.Ordinal)) { return ("", normalizedRoot); }
        var (repoPath, candidateFull) = ResolveAndVerifyRepoPath(normalizedRoot, rawPath, requireWriteAllowed, allowDirectory);
        return (repoPath.Value, candidateFull);
    }

    public RepoPath[] Enforce(string treeRoot, IReadOnlyList<string> rawPaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentNullException.ThrowIfNull(rawPaths);
        if (rawPaths.Count > MaxChangedFiles)
        { throw new SecurityException($"Path gate rejected change: {rawPaths.Count} files modified, exceeding the maximum of {MaxChangedFiles} files."); }

        var parsed = new List<RepoPath>(rawPaths.Count);
        foreach (var raw in rawPaths) { parsed.Add(ResolveAndVerifyRepoPath(treeRoot, raw, requireWriteAllowed: true, allowDirectory: false).Path); }
        return [.. parsed.Distinct().OrderBy(static p => p.Value, StringComparer.Ordinal)];
    }

    private (RepoPath Path, string FullPath) ResolveAndVerifyRepoPath(
        string treeRoot, string? rawPath, bool requireWriteAllowed, bool allowDirectory)
    {
        if (!RepoPath.TryParse(rawPath, out var repoPath))
        { throw new SecurityException($"Path gate rejected invalid, rooted, or traversal path '{rawPath}'."); }
        if (CheckAccess(repoPath!, requireWriteAllowed, allowDirectory) is { } refusal)
        { throw new SecurityException(refusal); }
        return (repoPath!, repoPath!.ResolveUnder(treeRoot, refuseLinks: true));
    }

    public string Describe()
    {
        var extensions = string.Join(", ", AllowedExtensions.Order(StringComparer.OrdinalIgnoreCase));
        var blocked = string.Join(", ", BlockedFileNames.Order(StringComparer.OrdinalIgnoreCase));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"1. Modify at most {MaxChangedFiles} files total, and ONLY touch files directly needed for the goal.\n"
            + $"2. Allowed extensions ONLY: {extensions}. NEVER touch dotfiles (.git, .github, .claude, etc.) or instruction files ({blocked}), or use path traversal/symlinks.");
    }

    public static string SanitizeCommitText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return string.Empty; }
        var cleaned = SkipCiTokenRegex().Replace(text.Replace("\r\n", "\n", StringComparison.Ordinal), string.Empty);
        if (cleaned.AsSpan().ContainsAny(DisallowedCommitChars)) { cleaned = DisallowedCommitCharsRegex().Replace(cleaned, string.Empty); }
        var lines = cleaned.Split('\n').Select(static raw => MultiSpaceRegex().Replace(raw, " ").Trim()).Where(static s => s.Length > 0);
        return string.Join('\n', lines).Trim();
    }

    public static string BuildCommitMessage(string goal, string? coderSummary)
    {
        var firstLine = FirstSanitizedLine(goal, 72);
        var title = firstLine.Contains(':', StringComparison.Ordinal) ? firstLine : $"feat(ino): {firstLine}";
        var cleanSummary = SanitizeCommitText(coderSummary);
        return string.IsNullOrWhiteSpace(cleanSummary) ? title : $"{title}\n\n{cleanSummary}";
    }

    public static string BuildPrTitle(string goal) => FirstSanitizedLine(goal, 80);

    private static string FirstSanitizedLine(string goal, int maxLength)
    {
        var firstLine = SanitizeCommitText(goal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "Automated change";
        return firstLine.Length <= maxLength ? firstLine : firstLine[..maxLength].TrimEnd() + "...";
    }

    [GeneratedRegex(@"\[\s*(?:skip\s+ci|ci\s+skip|no\s+ci|skip\s+actions|actions\s+skip)\s*\]|\bskip-checks\s*:\s*(?:true|false)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SkipCiTokenRegex();

    [GeneratedRegex(@"[\u0000-\u0008\u000B-\u001F\u007F-\u009F\u2028\u2029\u202A-\u202E\u2066-\u2069]", RegexOptions.CultureInvariant)]
    private static partial Regex DisallowedCommitCharsRegex();

    [GeneratedRegex(@" {2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();
}
