using System.Text.RegularExpressions;

namespace IntoChat.Sdk.Memory;

[GenerateSerializer, Immutable]
public readonly partial record struct MemoryScope
{
    public enum Variant : byte { Brain = 0, Agent = 1, Squad = 2, App = 3, Space = 4, Pack = 5 }

    private MemoryScope(Variant kind, string owner)
    {
        Kind = kind;
        Owner = owner;
    }

    public static MemoryScope Brain { get; } = new(Variant.Brain, string.Empty);
    public static MemoryScope Agent(string appId) => new(Variant.Agent, NormalizeAppId(appId));
    public static MemoryScope Squad(string conversationId) => new(Variant.Squad, NormalizeConversationId(conversationId));
    public static MemoryScope App(string appId) => new(Variant.App, NormalizeAppId(appId));
    public static MemoryScope Space(string spaceId) => new(Variant.Space, NormalizeConversationId(spaceId));
    public static MemoryScope Pack(string packId) => new(Variant.Pack, NormalizeAppId(packId));

    [Id(0)]
    public Variant Kind { get; init; }
    [Id(1)]
    public string Owner { get; init; }
    public bool IsAgentAssignable => Kind is Variant.Agent or Variant.App;
    public bool IsSharedSpace => Kind == Variant.Space;
    public bool IsPublicPack => Kind == Variant.Pack;
    public bool ReadsBrainBaseline => Kind is Variant.Agent or Variant.Squad or Variant.Space;

    public MemoryScope[] ReadLattice() => Kind switch
    {
        Variant.Agent or Variant.Squad or Variant.Space => [this, Brain],
        Variant.App or Variant.Pack => [this],
        _ => [this],
    };

    public bool MayRead(MemoryScope target) => target == this || (ReadsBrainBaseline && target == Brain);

    public override string ToString() => Kind switch
    {
        Variant.Agent => "memory/bots/" + Owner,
        Variant.Squad => "memory/squads/" + Owner,
        Variant.App => "memory/apps/" + Owner,
        Variant.Space => "memory/spaces/" + Owner,
        Variant.Pack => "memory/packs/" + Owner,
        _ => "memory",
    };

    public static MemoryScope FromMethodScope(string? scope)
        => TryParseKey(scope, out var parsed) ? parsed : Brain;

    public static bool TryParseKey(string? key, out MemoryScope scope)
        => TryParse(key, out scope, out _);

    private static bool TryParse(string? key, out MemoryScope scope, out bool isCanonical)
    {
        scope = Brain;
        isCanonical = false;
        if (string.IsNullOrWhiteSpace(key) || !string.Equals(key, key.Trim(), StringComparison.Ordinal)) { return false; }
        if (string.Equals(key, "memory", StringComparison.Ordinal)) { isCanonical = true; return true; }
        if (TryTail(key, "memory/bots/", AgentIdPattern(), out var appId)) { scope = new(Variant.Agent, appId); isCanonical = true; return true; }
        if (TryTail(key, "memory/squads/", ConversationPattern(), out var convId)) { scope = new(Variant.Squad, convId); isCanonical = true; return true; }
        if (TryTail(key, "memory/apps/", AgentIdPattern(), out var owner)) { scope = new(Variant.App, owner); isCanonical = true; return true; }
        if (TryTail(key, "memory/spaces/", ConversationPattern(), out var spaceId)) { scope = new(Variant.Space, spaceId); isCanonical = true; return true; }
        if (TryTail(key, "memory/packs/", AgentIdPattern(), out var packId)) { scope = new(Variant.Pack, packId); isCanonical = true; return true; }
        return false;
    }

    public static MemoryScope ForAppId(string appId) => App(appId);

    internal static string NormalizeAppId(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) { throw new ArgumentException("A memory scope needs an app id.", nameof(appId)); }
        var trimmed = appId.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal) || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Contains('\0', StringComparison.Ordinal) || trimmed.Any(char.IsControl))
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
        if (!key.StartsWith(prefix, StringComparison.Ordinal)) { return false; }
        var tail = key[prefix.Length..];
        if (tail.Contains("..", StringComparison.Ordinal) || !segment.IsMatch(tail)) { return false; }
        owner = tail;
        return true;
    }
}
