using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>The four memory scopes of a brain. Each is one <see cref="IMemory"/> neuron keyed by <see cref="MemoryScopes"/>.</summary>
public enum MemoryScopeKind
{
    /// <summary><c>memory</c>: the owner's shared baseline.</summary>
    BrainSystem = 0,

    /// <summary><c>memory/bots/{agentId}</c>: one specialist's own learnings; it also reads <see cref="BrainSystem"/>.</summary>
    AgentOverlay = 1,

    /// <summary><c>memory/squads/{conversationId}</c>: what a squad room learned together; it also reads <see cref="BrainSystem"/>.</summary>
    SquadShared = 2,

    /// <summary><c>memory/apps/{appId}</c>: patterns one app records and recalls for itself; it reads nothing else.</summary>
    AppMemory = 3,
}

/// <summary>
/// The visibility lattice over memory scopes. A scope reads itself and, for overlays and squads, the brain baseline;
/// it never reads a sibling scope, and the baseline never reads down into an overlay, squad or app.
/// </summary>
public static partial class MemoryScopes
{
    public const string BrainSystemKey = IMemory.DefaultKey;
    public const string AgentOverlayPrefix = BotMemoryScope.RootPrefix;
    public const string SquadSharedPrefix = "memory/squads/";
    public const string AppMemoryPrefix = "memory/apps/";

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerSegment();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ConversationSegment();

    public static string AgentOverlayFor(string agentAppId) => BotMemoryScope.RootFor(agentAppId);

    public static string SquadSharedFor(string conversationId)
    {
        var trimmed = conversationId?.Trim() ?? string.Empty;
        if (!ConversationSegment().IsMatch(trimmed) || trimmed.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Conversation id '{conversationId}' cannot name a squad memory scope.", nameof(conversationId));
        }

        return SquadSharedPrefix + trimmed;
    }

    public static string AppMemoryFor(string appId) => AppMemoryPrefix + BotMemoryScope.NormalizeAppId(appId);

    /// <summary>Parses a canonical scope key; false for anything else, including nested paths and traversal.</summary>
    public static bool TryParse(string? key, out MemoryScopeKind kind, out string owner)
    {
        kind = MemoryScopeKind.BrainSystem;
        owner = string.Empty;
        if (string.IsNullOrWhiteSpace(key) || !string.Equals(key, key.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(key, BrainSystemKey, StringComparison.Ordinal))
        {
            return true;
        }

        if (TryTail(key, AgentOverlayPrefix, OwnerSegment(), out owner))
        {
            kind = MemoryScopeKind.AgentOverlay;
            return true;
        }

        if (TryTail(key, SquadSharedPrefix, ConversationSegment(), out owner))
        {
            kind = MemoryScopeKind.SquadShared;
            return true;
        }

        if (TryTail(key, AppMemoryPrefix, OwnerSegment(), out owner))
        {
            kind = MemoryScopeKind.AppMemory;
            return true;
        }

        return false;
    }

    public static bool IsValid(string? key) => TryParse(key, out _, out _);

    /// <summary>True for a scope an agent definition may own (<see cref="MemoryScopeKind.AgentOverlay"/> or <see cref="MemoryScopeKind.AppMemory"/>).</summary>
    public static bool IsAgentAssignable(string? key)
        => TryParse(key, out var kind, out _) && kind is MemoryScopeKind.AgentOverlay or MemoryScopeKind.AppMemory;

    /// <summary>The scopes <paramref name="key"/> may read, itself first. Empty for an invalid key.</summary>
    public static string[] ReadLattice(string? key)
    {
        if (!TryParse(key, out var kind, out _))
        {
            return [];
        }

        return kind switch
        {
            MemoryScopeKind.AgentOverlay or MemoryScopeKind.SquadShared => [key!, BrainSystemKey],
            _ => [key!],
        };
    }

    /// <summary>
    /// The key of an agent's companion neurons (session journal, working memory): its own scope key when it has one,
    /// otherwise <paramref name="sharedKey"/>, the owner's shared instance.
    /// </summary>
    public static string CompanionKey(string? agentScopeKey, string sharedKey)
        => IsAgentAssignable(agentScopeKey) ? agentScopeKey! : sharedKey;

    public static bool CanRead(string? readerKey, string? targetKey)
        => targetKey is not null && ReadLattice(readerKey).Contains(targetKey, StringComparer.Ordinal);

    private static bool TryTail(string key, string prefix, Regex segment, out string owner)
    {
        owner = string.Empty;
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var tail = key[prefix.Length..];
        if (tail.Contains("..", StringComparison.Ordinal) || !segment.IsMatch(tail))
        {
            return false;
        }

        owner = tail;
        return true;
    }
}
