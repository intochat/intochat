using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static partial class WorkbenchTextAndGitHelpers
{
    [GeneratedRegex(@"^(?<indent>\s*)(?:abstract\s+|sealed\s+|base\s+|final\s+|interface\s+|mixin\s+)*(?<kind>class|mixin|enum|extension|typedef)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex DartTypeRegex();

    [GeneratedRegex(@"^\s*(?:@override\s+)?(?:static\s+)?(?:Future<[^>]+>|Stream<[^>]+>|Widget|[A-Za-z_][A-Za-z0-9_<>,?]*)\s+(?<name>[a-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DartMethodRegex();

    public static InoDartOutlineItem[] ParseDartOutline(string text)
    {
        var lines = text.Split('\n');
        var items = new List<InoDartOutlineItem>();
        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i].TrimEnd('\r');
            var typeMatch = DartTypeRegex().Match(rawLine);
            if (typeMatch.Success) { items.Add(new(typeMatch.Groups["kind"].Value, typeMatch.Groups["name"].Value, rawLine.Trim().TrimEnd('{').Trim(), i + 1)); continue; }
            var methodMatch = DartMethodRegex().Match(rawLine);
            if (methodMatch.Success && methodMatch.Groups["name"].Value is var name and not ("if" or "for" or "while" or "switch" or "catch" or "return"))
            { items.Add(new("method", name, rawLine.Trim().TrimEnd('{').Trim(), i + 1)); }
        }
        return [.. items];
    }

    public static async Task<InoDartDiagnostic[]> DartAnalyzeAsync(
        Func<string, string[], string, int, CancellationToken, Task<HostProcessResult>> runProcess, string root, string subDirectory, CancellationToken ct)
    {
        var targetDir = string.IsNullOrWhiteSpace(subDirectory) || subDirectory == "." ? root : PathConfinement.ResolveUnder(root, NormalizeRelative(subDirectory), refuseLinks: true);
        if (!Directory.Exists(targetDir)) { return []; }
        var dartExe = ExecutableLocator.Resolve("dart");
        var isBatch = dartExe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || dartExe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var cmdRes = await runProcess(isBatch ? "cmd.exe" : dartExe, isBatch ? ["/c", dartExe, "analyze", "--format=machine"] : ["analyze", "--format=machine"], targetDir, WorkbenchCommandService.MaxGrainSubprocessSeconds, ct).ConfigureAwait(false);
        return ParseDartDiagnostics(root, cmdRes.Output + "\n" + cmdRes.Error);
    }

    private static InoDartDiagnostic[] ParseDartDiagnostics(string root, string combined)
    {
        var diags = new List<InoDartDiagnostic>();
        foreach (var line in combined.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('|');
            if (p.Length >= 8 && int.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ln) && int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var col))
            {
                var rel = Path.IsPathRooted(p[3]) ? Path.GetRelativePath(root, p[3]).Replace('\\', '/') : p[3].Replace('\\', '/');
                diags.Add(new InoDartDiagnostic(p[2], p[0], string.Join("|", p.Skip(7)), rel, ln, col));
            }
        }
        return [.. diags];
    }

    public static string ApplySingleReplacement(string original, string target, string replacement, string relPath)
    {
        if (original.Contains(target, StringComparison.Ordinal)) { return ReplaceFirst(original, target, replacement); }
        var normOrig = original.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normTarget = target.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normOrig.Contains(normTarget, StringComparison.Ordinal))
        { throw new InvalidOperationException($"Target text was not found in '{relPath}'. Read the file first to confirm exact lines."); }
        var updatedNorm = ReplaceFirst(normOrig, normTarget, replacement.Replace("\r\n", "\n", StringComparison.Ordinal));
        return original.Contains("\r\n", StringComparison.Ordinal) ? updatedNorm.Replace("\n", "\r\n", StringComparison.Ordinal) : updatedNorm;
    }

    public static void EnsureRelativeNotGitMetadata(string rel)
    {
        if (string.Equals(rel, ".git", StringComparison.OrdinalIgnoreCase) || rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
        { throw new SecurityException("Direct modification of .git metadata is prohibited."); }
    }

    public static void EnsureNotGitPointerOrRestricted(string fullTarget, string worktreeRoot)
        => EnsureRelativeNotGitMetadata(Path.GetRelativePath(worktreeRoot, fullTarget).Replace('\\', '/'));

    public static string NormalizeRelative(string raw) => raw.Trim().Replace('\\', '/').TrimStart('/');
    private static string ReplaceFirst(string src, string target, string repl)
        => src.IndexOf(target, StringComparison.Ordinal) is >= 0 and var pos ? string.Concat(src.AsSpan(0, pos), repl, src.AsSpan(pos + target.Length)) : src;

    public static string SanitizeGoalSlug(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var prevDash = true;
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); prevDash = false; }
            else if (!prevDash) { sb.Append('-'); prevDash = true; }
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length == 0) { slug = "change"; }
        return slug.Length <= 36 ? slug : slug[..36].TrimEnd('-');
    }

    public static string ValidateGitRef(string raw)
    {
        var trimmed = raw.Trim();
        return string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith('-') || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? throw new ArgumentException($"Invalid git ref '{raw}'.", nameof(raw)) : trimmed;
    }

    public static string StripUrlCredentials(string rawUrl)
        => Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo)
            ? new UriBuilder(uri) { UserName = string.Empty, Password = string.Empty }.Uri.ToString() : rawUrl;

    public static bool IsLocalFilesystemRemote(string remoteUrl)
    {
        var u = remoteUrl.Trim();
        return !(u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || u.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
            && (u.StartsWith("file://", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(u) || Directory.Exists(u));
    }

    public static string NormalizeTargetExperience(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "software-engineering"; }
        return raw.Trim().TrimStart('@').ToLowerInvariant() switch
        {
            "" or "intochat/software-engineering" or "into-chat/software-engineering" => "software-engineering",
            "intochat/creative-studio" or "into-chat/creative-studio" => "creative-studio",
            "intochat/mission-planner" or "into-chat/mission-planner" or "planner" or "plan" => "mission-planner",
            "intochat/self-hosting-factory" or "into-chat/self-hosting-factory" => "self-hosting",
            var t => t,
        };
    }

    public static string NormalizeConversationId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "main"; }
        var trimmed = raw.Trim().TrimStart('/');
        if (trimmed.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)) { trimmed = trimmed["conversations/".Length..].Trim(); }
        return string.IsNullOrWhiteSpace(trimmed) ? "main" : trimmed.Replace('/', '-');
    }

    public static string FormatCommandTitle(string executable, string[] args)
    {
        var joined = args.Length == 0 ? executable.Trim() : $"{executable.Trim()} {string.Join(' ', args)}";
        return joined.Length <= 80 ? joined : joined[..80] + "…";
    }
}
