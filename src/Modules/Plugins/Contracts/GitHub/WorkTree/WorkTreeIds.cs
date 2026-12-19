using System.Buffers;
using System.Globalization;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

internal sealed class ValidatedStringJsonConverter<T> : JsonConverter<T>
    where T : class, IParsable<T>
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) { return null; }
        if (reader.TokenType != JsonTokenType.String) { throw new JsonException($"Expected string for {typeof(T).Name}."); }
        return T.TryParse(reader.GetString(), CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new JsonException($"Invalid {typeof(T).Name} value.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}

[JsonConverter(typeof(ValidatedStringJsonConverter<RepositoryId>))]
public sealed record RepositoryId : IParsable<RepositoryId>
{
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create(":?*\\[~^");

    private RepositoryId(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? raw, out RepositoryId? id)
    {
        id = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("./", StringComparison.Ordinal) || raw.StartsWith(".\\", StringComparison.Ordinal))
        { return false; }

        var trimmed = raw.Trim();
        if (trimmed.Length is 0 or > 128 || trimmed.StartsWith('/') || trimmed.EndsWith('/')
            || trimmed.Contains("//", StringComparison.Ordinal) || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.AsSpan().ContainsAny(DisallowedChars) || trimmed.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c)))
        { return false; }

        id = new RepositoryId(trimmed);
        return true;
    }

    public static RepositoryId Parse(string raw)
        => TryParse(raw, out var id) ? id! : throw new ArgumentException($"Invalid repository identifier '{raw}'.", nameof(raw));

    static RepositoryId IParsable<RepositoryId>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static bool IParsable<RepositoryId>.TryParse(string? s, IFormatProvider? provider, out RepositoryId result)
    {
        var ok = TryParse(s, out var parsed);
        result = parsed!;
        return ok;
    }

    public override string ToString() => Value;
}

[JsonConverter(typeof(ValidatedStringJsonConverter<BranchName>))]
public sealed partial record BranchName : IParsable<BranchName>
{
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create("\\?*[~^:");

    private BranchName(string value) => Value = value;

    public string Value { get; }
    public bool IsFeatureBranch => Value.StartsWith("ino/", StringComparison.Ordinal);
    public string RemoteRef => $"refs/heads/{Value}";

    public static bool TryParse(string? raw, out BranchName? branch)
    {
        branch = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("./", StringComparison.Ordinal) || raw.StartsWith(".\\", StringComparison.Ordinal))
        { return false; }

        var trimmed = raw.Trim();
        if (HasInvalidBranchShape(trimmed) || trimmed.AsSpan().ContainsAny(DisallowedChars)
            || trimmed.Any(static c => char.IsControl(c) || char.IsWhiteSpace(c))
            || trimmed.Split('/').Any(static s => s.Length == 0 || s.StartsWith('.') || s.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
        { return false; }

        branch = new BranchName(trimmed);
        return true;
    }

    private static bool HasInvalidBranchShape(string trimmed)
        => trimmed.Length is 0 or > 200 || trimmed.StartsWith('-') || trimmed.StartsWith('/') || trimmed.EndsWith('/')
        || trimmed.EndsWith('.') || trimmed.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
        || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Contains("@{", StringComparison.Ordinal)
        || trimmed.Contains("//", StringComparison.Ordinal) || trimmed == "@";

    public static BranchName Parse(string raw)
        => TryParse(raw, out var branch) ? branch! : throw new ArgumentException($"Invalid Git branch name '{raw}'.", nameof(raw));

    static BranchName IParsable<BranchName>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static bool IParsable<BranchName>.TryParse(string? s, IFormatProvider? provider, out BranchName result)
    {
        var ok = TryParse(s, out var parsed);
        result = parsed!;
        return ok;
    }

    public static BranchName FromRequestedBase(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        var clean = raw.Trim();
        return Parse(clean.StartsWith("origin/", StringComparison.Ordinal) ? clean["origin/".Length..] : clean);
    }

    public static BranchName CreateFeatureBranch(string goal, string runId)
        => Parse($"ino/{SlugifyGoal(goal)}-{ShortRun(runId)}");

    public static BranchName CreateParallelFeatureBranch(string goal, string runId, int instanceIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instanceIndex);
        return Parse(string.Create(CultureInfo.InvariantCulture, $"ino/{SlugifyGoal(goal)}-{ShortRun(runId)}-w{instanceIndex + 1}"));
    }

    private static string ShortRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        var safeRun = SanitizeSegment(runId);
        return safeRun.Length <= 8 ? safeRun : safeRun[..8];
    }

    public static string SanitizeSegment(string value)
    {
        var chars = new char[value.Length];
        var len = 0;
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_') { chars[len++] = char.ToLowerInvariant(ch); }
            else if (ch is '/' or '.' or ' ') { chars[len++] = '-'; }
        }

        var res = CollapseHyphensRegex().Replace(new string(chars, 0, len), "-").Trim('-');
        return res.Length == 0 ? "run" : (res.Length <= 40 ? res : res[..40].TrimEnd('-'));
    }

    internal static string SlugifyGoal(string goal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        var chars = new char[goal.Length];
        for (var i = 0; i < goal.Length; i++) { chars[i] = char.IsAsciiLetterOrDigit(goal[i]) ? char.ToLowerInvariant(goal[i]) : '-'; }
        var slug = CollapseHyphensRegex().Replace(new string(chars), "-").Trim('-');
        return slug.Length == 0 ? "change" : (slug.Length <= 28 ? slug : slug[..28].TrimEnd('-'));
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"-{2,}")]
    private static partial Regex CollapseHyphensRegex();
}

[JsonConverter(typeof(ValidatedStringJsonConverter<CommitSha>))]
public sealed record CommitSha : IParsable<CommitSha>
{
    private CommitSha(string value) => Value = value;

    public string Value { get; }
    public string Short => Value[..8];

    public static bool TryParse(string? raw, out CommitSha? sha)
    {
        sha = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("./", StringComparison.Ordinal) || raw.StartsWith(".\\", StringComparison.Ordinal))
        { return false; }

        var trimmed = raw.Trim();
        if (trimmed.Length != 40 || !trimmed.All(char.IsAsciiHexDigit)) { return false; }
        sha = new CommitSha(trimmed.ToLowerInvariant());
        return true;
    }

    public static CommitSha Parse(string raw)
        => TryParse(raw, out var sha) ? sha! : throw new ArgumentException($"Invalid 40-character commit SHA '{raw}'.", nameof(raw));

    static CommitSha IParsable<CommitSha>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static bool IParsable<CommitSha>.TryParse(string? s, IFormatProvider? provider, out CommitSha result)
    {
        var ok = TryParse(s, out var parsed);
        result = parsed!;
        return ok;
    }

    public override string ToString() => Value;
}

[JsonConverter(typeof(ValidatedStringJsonConverter<RepoPath>))]
public sealed record RepoPath : IParsable<RepoPath>
{
    private RepoPath(string value) => Value = value;

    public string Value { get; }
    public IReadOnlyList<string> Segments => Value.Split('/');
    public string FileName => Segments[^1];
    public string Extension => Path.GetExtension(FileName);
    public bool IsCSharp => string.Equals(Extension, ".cs", StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? raw, out RepoPath? path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("./", StringComparison.Ordinal)
            || raw.StartsWith(".\\", StringComparison.Ordinal) || raw.Any(char.IsControl))
        { return false; }

        var trimmed = raw.Trim();
        var normalized = trimmed.Replace('\\', '/');
        if (normalized.Length == 0 || normalized.StartsWith('/') || Path.IsPathRooted(normalized) || !PathConfinement.TryNormalizeRelative(trimmed, out var safe))
        { return false; }

        path = new RepoPath(safe);
        return true;
    }

    public static RepoPath Parse(string raw)
        => TryParse(raw, out var path) ? path! : throw new ArgumentException($"Invalid or escaping repository path '{raw}'.", nameof(raw));

    static RepoPath IParsable<RepoPath>.Parse(string s, IFormatProvider? provider) => Parse(s);

    static bool IParsable<RepoPath>.TryParse(string? s, IFormatProvider? provider, out RepoPath result)
    {
        var ok = TryParse(s, out var parsed);
        result = parsed!;
        return ok;
    }

    public string ResolveUnder(string treeRoot, bool refuseLinks = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        try { return PathConfinement.ResolveUnder(treeRoot, Value, refuseLinks); }
        catch (ConfinementDenied denied) when (denied.Reason == ConfinementReason.LinkEscape)
        { throw new SecurityException($"Path gate rejected symlink or reparse point under worktree root: '{Value}'.", denied); }
        catch (ConfinementDenied denied)
        { throw new SecurityException($"Path gate rejected path escaping worktree root: '{Value}'.", denied); }
    }

    public override string ToString() => Value;
}
