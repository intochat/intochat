using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Memory isolation scope for a custom specialist bot (<see cref="AppAgent"/>).
/// </summary>
public enum MemoryScope
{
    /// <summary>No durable memory recall or persistence.</summary>
    None = 0,

    /// <summary>
    /// Durable memory strictly confined to <c>memory/bots/{appId}</c> with cross-bot and host-secret isolation.
    /// </summary>
    IsolatedBotScope = 1,
}

/// <summary>
/// Validation and normalization rules for custom specialist bot handles (e.g. <c>@reviewer</c>, <c>@sql-analyst</c>).
/// </summary>
public static partial class AppAgentHandle
{
    public const string ReservedInoHandle = "@ino";
    public const int MinSlugLength = 2;
    public const int MaxSlugLength = 32;

    [GeneratedRegex("^[a-z][a-z0-9-]{1,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandleSlugPattern();

    /// <summary>
    /// Normalizes a raw handle (with or without leading <c>@</c>) into canonical lowercase <c>@slug</c> form.
    /// Rejects invalid syntax and the reserved <c>@ino</c> handle.
    /// </summary>
    public static string Normalize(string? rawHandle)
    {
        if (!TryNormalize(rawHandle, out var normalized, out var error))
        {
            throw new InvalidDataException(error);
        }

        return normalized;
    }

    /// <summary>
    /// Attempts to normalize a raw specialist handle, returning a user-actionable error when invalid.
    /// </summary>
    public static bool TryNormalize(string? rawHandle, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawHandle))
        {
            error = "Specialist handle must be non-empty (for example '@reviewer' or '@sql-analyst').";
            return false;
        }

        var trimmed = rawHandle.Trim();
        var slug = trimmed.StartsWith('@') ? trimmed[1..] : trimmed;
        slug = slug.ToLowerInvariant();

        if (slug.Length < MinSlugLength || slug.Length > MaxSlugLength
            || slug.EndsWith('-')
            || slug.Contains("--", StringComparison.Ordinal)
            || !HandleSlugPattern().IsMatch(slug))
        {
            error = $"Specialist handle '{rawHandle.Trim()}' is invalid. Use '@name' with 2-32 lowercase letters, digits, or single hyphens (starting with a letter, not ending with '-').";
            return false;
        }

        var candidate = "@" + slug;
        if (string.Equals(candidate, ReservedInoHandle, StringComparison.Ordinal))
        {
            error = "Handle '@ino' is reserved for Ino and cannot be assigned to a custom specialist.";
            return false;
        }

        normalized = candidate;
        return true;
    }
}

/// <summary>
/// The universal agent capability baseline and the fail-closed allowlist built from it. Every owner-trusted agent (Ino, a custom
/// specialist, a squad lead or member) acts on the same baseline; agents differ by persona, memory scope and preferred contracts.
/// A specialist's declared <see cref="AppAgent.AllowedContracts"/> are preferences inside the baseline and never widen it:
/// identity, secrets, custody, settings, host/kernel, confirmation and device-shell contracts are not in it and are always denied.
/// A cross-brain shared thread confines every agent to its room tools whatever this baseline says.
/// </summary>
public static class AppAgentContractPolicy
{
    private static readonly string[] CuratedContracts =
    [
        typeof(IData).FullName!,
        typeof(IFiles).FullName!,
        typeof(IFocus).FullName!,
        "IntoChat.OS.Modules.AI.Memory.IBrainMemory",
        "IntoChat.OS.Modules.AI.Memory.IMemory",
        "IntoChat.OS.Modules.AI.Memory.IMemoryEntry",
        "IntoChat.OS.Modules.AI.Memory.IPersonalMemory",
        "IntoChat.OS.Modules.AI.Memory.IWorkingMemory",
        "IntoChat.OS.Modules.AI.Memory.ISessionJournal",
        "IntoChat.OS.Modules.AI.Agents.Context.IUiIntrospector",
        "IntoChat.Aspire.IAspire",
        typeof(Trace.ITraceReader).FullName!,
        typeof(Tasks.ITasks).FullName!,
        "IntoChat.OS.Modules.Microsoft.GitHub.IGitHubRepo",
        "IntoChat.OS.Modules.Microsoft.GitHub.IGitHubIssue",
        "IntoChat.OS.Modules.Microsoft.GitHub.IGitHubPullRequest",
        "IntoChat.OS.Modules.Mcp.IMcpToolConnection",
        "IntoChat.OS.Modules.ArtCraft.IArtCraftStudio",
        "IntoChat.OS.Modules.Web.IWebSearch",
        "IntoChat.OS.Modules.Web.IWebRead",
        "IntoChat.OS.Modules.Microsoft.Roslyn.ICodeGraph",
        "IntoChat.OS.Modules.Flutter.IFlutter",
        typeof(Behaviors.ISkill).FullName!,
        typeof(Behaviors.IBehaviorAuthoring).FullName!,
        typeof(Behaviors.ILiveChartWriter).FullName!,
    ];

    private static readonly string[] CuratedContexts =
    [
        "context/user.profile",
        "context/working.memory",
        "context/session.journal",
        "context/conversation.summary",
        "context/conversation.inference",
        "context/apps.capabilities",
        "context/security.posture",
        "context/ui.focus",
        "context/ui.state",
        "context/memory.recall",
        "context/personal.standing",
    ];

    private static readonly string[] AdditionalAllowedContracts =
    [
        "IntoChat.OS.Modules.AI.Memory.IMemoryEntry",
        "IntoChat.OS.Modules.AI.Memory.ISessionJournal",
    ];

    /// <summary>The universal agent capability baseline, in the order agents are given it.</summary>
    public static string[] UniversalBaselineContracts =>
        [.. CuratedContracts.Where(static c => !AdditionalAllowedContracts.Contains(c, StringComparer.Ordinal))];

    /// <summary>The universal owner-trusted agent context baseline.</summary>
    public static string[] UniversalBaselineContexts => [.. CuratedContexts];

    public static string[] CuratedAllowedContracts => [.. CuratedContracts];

    private static readonly HashSet<string> AllowedSet = new(CuratedContracts, StringComparer.Ordinal);

    /// <summary>Returns <see langword="true"/> only when <paramref name="contractFullName"/> is on the curated least-privilege allowlist.</summary>
    public static bool IsAllowedContract(string? contractFullName)
        => !string.IsNullOrWhiteSpace(contractFullName) && AllowedSet.Contains(contractFullName.Trim());

    /// <summary>
    /// Validates <paramref name="requestedContracts"/> fail-closed, returning a concrete normalized array.
    /// Throws <see cref="InvalidDataException"/> on blank, duplicate, or disallowed contracts; never silently widens or strips.
    /// </summary>
    public static string[] ValidateForManifest(string[]? requestedContracts)
    {
        if (requestedContracts is null || requestedContracts.Length == 0)
        {
            return [];
        }

        var result = new string[requestedContracts.Length];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < requestedContracts.Length; i++)
        {
            var raw = requestedContracts[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new InvalidDataException("Every allowed contract entry must be a non-empty contract name.");
            }

            var contract = raw.Trim();
            if (!seen.Add(contract))
            {
                throw new InvalidDataException($"Allowed contract '{contract}' is listed more than once.");
            }

            if (!IsAllowedContract(contract))
            {
                throw new InvalidDataException(
                    $"Contract '{contract}' is not permitted for custom specialist bots (fail-closed least-privilege policy).");
            }

            result[i] = contract;
        }

        return result;
    }
}

/// <summary>
/// Format and same-brain confinement rules for specialist <see cref="AppAgent.ToolSources"/> connection keys
/// (<c>{brain}/connection/{connector}/{name}</c>).
/// </summary>
public static partial class AppAgentToolSourcePolicy
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSegmentPattern();

    /// <summary>
    /// Validates that <paramref name="rawKey"/> is a canonical, traversal-free connection key
    /// (<c>{brain}/connection/{connector}/{name}</c>) and returns the trimmed key and owning brain id.
    /// </summary>
    public static (string Key, string BrainId) ValidateKeyFormat(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey) || rawKey.Length > 512 || rawKey.Any(char.IsControl))
        {
            throw new InvalidDataException("Every agent tool source must be a non-empty connection key of the form '{brain}/connection/{connector}/{name}'.");
        }

        var trimmed = rawKey.Trim();
        var unescaped = Uri.UnescapeDataString(trimmed);
        if (trimmed.Contains('\\', StringComparison.Ordinal)
            || unescaped.Contains('\\', StringComparison.Ordinal)
            || !string.Equals(trimmed, unescaped, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Agent tool source '{trimmed}' contains invalid or escaped path characters.");
        }

        var parts = trimmed.Split('/', StringSplitOptions.None);
        if (parts.Length != 4
            || !string.Equals(parts[1], "connection", StringComparison.Ordinal)
            || !SafeSegmentPattern().IsMatch(parts[0])
            || !SafeSegmentPattern().IsMatch(parts[2])
            || !SafeSegmentPattern().IsMatch(parts[3]))
        {
            throw new InvalidDataException(
                $"Agent tool source '{trimmed}' must match canonical connection key format '{{brain}}/connection/{{connector}}/{{name}}'.");
        }

        return (trimmed, parts[0]);
    }

    /// <summary>
    /// Validates format and enforces same-brain ownership fail-closed: throws <see cref="UnauthorizedAccessException"/>
    /// whenever <paramref name="rawKey"/> belongs to another brain.
    /// </summary>
    public static string ValidateSameBrain(string? rawKey, string expectedBrainId)
    {
        if (string.IsNullOrWhiteSpace(expectedBrainId))
        {
            throw new UnauthorizedAccessException("Cannot validate tool source ownership without an active brain id.");
        }

        var (key, sourceBrain) = ValidateKeyFormat(rawKey);
        if (!string.Equals(sourceBrain, expectedBrainId.Trim(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Tool source '{key}' belongs to brain '{sourceBrain}' and cannot be accessed from brain '{expectedBrainId.Trim()}'.");
        }

        return key;
    }
}

/// <summary>
/// Pure-data agent declaration on an <see cref="AppManifest"/> (Rung 1 agent app / custom specialist bot).
/// </summary>
public sealed record AppAgent(
    string Instructions,
    ModelSelection? Model = null,
    string[]? Starters = null,
    string[]? Tools = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string? Handle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? AllowedContracts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    string[]? ToolSources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    MemoryScope MemoryScope = MemoryScope.None)
{
    public bool Equals(AppAgent? other) => other is not null
        && string.Equals(Instructions, other.Instructions, StringComparison.Ordinal)
        && EqualityComparer<ModelSelection?>.Default.Equals(Model, other.Model)
        && SequenceEqual(Starters, other.Starters)
        && SequenceEqual(Tools, other.Tools)
        && string.Equals(Handle, other.Handle, StringComparison.Ordinal)
        && SequenceEqual(AllowedContracts, other.AllowedContracts)
        && SequenceEqual(ToolSources, other.ToolSources)
        && MemoryScope == other.MemoryScope;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Instructions, StringComparer.Ordinal);
        hash.Add(Model);
        AddSequence(ref hash, Starters);
        AddSequence(ref hash, Tools);
        hash.Add(Handle, StringComparer.Ordinal);
        AddSequence(ref hash, AllowedContracts);
        AddSequence(ref hash, ToolSources);
        hash.Add(MemoryScope);
        return hash.ToHashCode();
    }

    private static bool SequenceEqual(string[]? left, string[]? right)
        => (left ?? []).SequenceEqual(right ?? [], StringComparer.Ordinal);

    private static void AddSequence(ref HashCode hash, string[]? items)
    {
        foreach (var item in items ?? [])
        {
            hash.Add(item, StringComparer.Ordinal);
        }
    }
}
