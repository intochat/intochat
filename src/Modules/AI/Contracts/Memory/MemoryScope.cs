using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Where a memory entry belongs inside one brain. A closed union stored as data on every note, fact, episode and edge;
/// it is never a grain key (one <c>ai.memory</c> grain holds every scope of a brain).
/// <see cref="Kind"/> is a storage discriminator only: the C# shape of the scope is its variant (no enum switch in callers).
/// </summary>
public readonly partial record struct MemoryScope
{
    public enum Variant : byte
    {
        Brain = 0,
        Agent = 1,
        Squad = 2,
        App = 3,
    }

    private MemoryScope(Variant kind, string owner)
    {
        Kind = kind;
        Owner = owner;
    }

    /// <summary>The owner's shared baseline (<c>memory</c>); every overlay reads it and it reads nothing down.</summary>
    public static MemoryScope Brain { get; } = new(Variant.Brain, string.Empty);

    /// <summary>A specialist's own overlay (<c>memory/bots/{appId}</c>): reads itself and <see cref="Brain"/>.</summary>
    public static MemoryScope Agent(string appId) => new(Variant.Agent, NormalizeAppId(appId));

    /// <summary>A squad room's shared overlay (<c>memory/squads/{conversationId}</c>): reads itself and <see cref="Brain"/>.</summary>
    public static MemoryScope Squad(string conversationId) => new(Variant.Squad, NormalizeConversationId(conversationId));

    /// <summary>One app's isolated memory (<c>memory/apps/{appId}</c>): reads only itself.</summary>
    public static MemoryScope App(string appId) => new(Variant.App, NormalizeAppId(appId));

    /// <summary>Storage discriminator; callers discriminate by variant semantics, not by this value.</summary>
    public Variant Kind { get; }

    /// <summary>The appId or conversationId of an overlay; empty for <see cref="Brain"/>.</summary>
    public string Owner { get; }

    /// <summary>True for the scopes an agent definition may be assigned: <see cref="Agent"/> and <see cref="App"/>.</summary>
    public bool IsAgentAssignable => Kind is Variant.Agent or Variant.App;

    /// <summary>True when this scope may be read from the brain baseline.</summary>
    public bool ReadsBrainBaseline => Kind is Variant.Agent or Variant.Squad;

    /// <summary>The scopes this one may read, itself first: overlays also read the baseline; siblings never read each other.</summary>
    public MemoryScope[] ReadLattice()
        => Kind switch
        {
            Variant.Agent or Variant.Squad => [this, Brain],
            Variant.App => [this],
            _ => [this],
        };

    /// <summary>True when <paramref name="target"/> is in this scope's read lattice.</summary>
    public bool MayRead(MemoryScope target) => target == this || (ReadsBrainBaseline && target == Brain);

    /// <summary>
    /// Key shown to callers and in search refs: <c>memory</c>, <c>memory/bots/{appId}</c>,
    /// <c>memory/squads/{conversationId}</c> or <c>memory/apps/{appId}</c>.
    /// </summary>
    public override string ToString()
        => Kind switch
        {
            Variant.Agent => "memory/bots/" + Owner,
            Variant.Squad => "memory/squads/" + Owner,
            Variant.App => "memory/apps/" + Owner,
            _ => "memory",
        };

    /// <summary>Parses the canonical method-scope string: <c>owner</c>/<c>global</c> and anything else is the brain baseline.</summary>
    public static MemoryScope FromMethodScope(string? scope)
    {
        if (TryParseKey(scope, out var parsed))
        {
            return parsed;
        }

        return Brain;
    }

    /// <summary>Parses a canonical grain-style key; false for anything else, including nested paths and traversal.</summary>
    public static bool TryParseKey(string? key, out MemoryScope scope)
        => TryParse(key, out scope, out _);

    private static bool TryParse(string? key, out MemoryScope scope, out bool isCanonical)
    {
        scope = Brain;
        isCanonical = false;
        if (string.IsNullOrWhiteSpace(key) || !string.Equals(key, key.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(key, "memory", StringComparison.Ordinal))
        {
            isCanonical = true;
            return true;
        }

        if (TryTail(key, "memory/bots/", AgentIdPattern(), out var appId))
        {
            scope = new MemoryScope(Variant.Agent, appId);
            isCanonical = true;
            return true;
        }

        if (TryTail(key, "memory/squads/", ConversationPattern(), out var conversationId))
        {
            scope = new MemoryScope(Variant.Squad, conversationId);
            isCanonical = true;
            return true;
        }

        if (TryTail(key, "memory/apps/", AgentIdPattern(), out var owner))
        {
            scope = new MemoryScope(Variant.App, owner);
            isCanonical = true;
            return true;
        }

        return false;
    }

    /// <summary>Builds a scope from an agent-derived identifier: an isolated app root or the agent's own overlay.</summary>
    public static MemoryScope ForAppId(string appId) => App(appId);

    internal static string NormalizeAppId(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new ArgumentException("A memory scope needs an app id.", nameof(appId));
        }

        var trimmed = appId.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\0', StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"App id '{appId}' contains disallowed path characters.", nameof(appId));
        }

        var normalized = trimmed.ToLowerInvariant();
        if (!AgentIdPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"App id '{appId}' must contain only lowercase letters, digits, '-' or '_'.", nameof(appId));
        }

        return normalized;
    }

    internal static string NormalizeConversationId(string? conversationId)
    {
        var trimmed = conversationId?.Trim() ?? string.Empty;
        if (!ConversationPattern().IsMatch(trimmed) || trimmed.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Conversation id '{conversationId}' cannot name a squad memory scope.", nameof(conversationId));
        }

        return trimmed;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex AgentIdPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ConversationPattern();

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
