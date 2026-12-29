using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class AgentAppPolicy
{
    public const string ConversationPrefix = "agent-";

    public static ConversationId ConversationOf(string appId) => ConversationId.Parse(ConversationPrefix + NormalizeAppId(appId));
    public static string AgentIdOf(string appId) => ConversationPrefix + NormalizeAppId(appId);

    public static bool TryAppIdOf(string? conversationId, out string appId)
    {
        appId = string.Empty;
        if (string.IsNullOrWhiteSpace(conversationId)) { return false; }
        var trimmed = conversationId.Trim();
        if (!trimmed.StartsWith(ConversationPrefix, StringComparison.Ordinal) || trimmed.Length <= ConversationPrefix.Length) { return false; }
        var candidate = trimmed[ConversationPrefix.Length..];
        if (candidate.Contains('/', StringComparison.Ordinal) || candidate.Contains('\\', StringComparison.Ordinal)) { return false; }
        try { appId = NormalizeAppId(candidate); return true; }
        catch (ArgumentException) { return false; }
    }

    public static string NormalizeHandle(string? rawHandle) => AppAgentHandle.Normalize(rawHandle);
    public static bool TryNormalizeHandle(string? rawHandle, out string normalized, out string? error) => AppAgentHandle.TryNormalize(rawHandle, out normalized, out error);

    public static AgentDefinition Definition(SoftwareScreenSpec app, IReadOnlyDictionary<string, string>? boundSlots, string? appId = null, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        var agent = app.Agent ?? throw new InvalidOperationException("App manifest does not declare an agent.");
        if (!Enum.IsDefined(agent.MemoryScope)) { throw new InvalidOperationException($"Unsupported specialist memory scope '{agent.MemoryScope}'."); }
        var normalizedHandle = agent.Handle is not null ? AppAgentHandle.Normalize(agent.Handle) : null;
        var sources = CollectValidatedToolSources(app, agent, boundSlots, brainId);
        var memoryScopeKey = ResolveMemoryScopeKey(agent.MemoryScope, appId);
        string[] contexts = string.IsNullOrWhiteSpace(appId)
            ? [.. UniversalAgentCapabilities.SharedContextNames.Select(static name => "context/" + name)]
            : UniversalAgentCapabilities.SpecialistContexts(appId);
        var instructions = string.IsNullOrWhiteSpace(agent.Instructions)
            ? UniversalAgentCapabilities.ToolGuide.Trim()
            : agent.Instructions.TrimEnd() + "\n\n" + UniversalAgentCapabilities.ToolGuide.Trim();
        return new AgentDefinition
        {
            DisplayName = string.IsNullOrWhiteSpace(app.Title) ? "Agent" : app.Title.Trim(),
            Description = app.Description ?? string.Empty,
            Instructions = instructions,
            Model = agent.Model,
            Contexts = contexts,
            IncludeComponentOperations = true,
            ToolSources = sources.Count == 0 ? null : [.. sources],
            MemoryScopeKey = memoryScopeKey,
            Handle = normalizedHandle,
        };
    }

    public static bool SameSeat(AgentDefinition? seated, AgentDefinition wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (seated is null) { return false; }
        return string.Equals(seated.DisplayName, wanted.DisplayName, StringComparison.Ordinal)
            && string.Equals(seated.Description, wanted.Description, StringComparison.Ordinal)
            && string.Equals(seated.Instructions, wanted.Instructions, StringComparison.Ordinal)
            && string.Equals(seated.Handle, wanted.Handle, StringComparison.Ordinal)
            && Equals(seated.Model, wanted.Model)
            && seated.IncludeComponentOperations == wanted.IncludeComponentOperations
            && (seated.Contexts ?? []).SequenceEqual(wanted.Contexts ?? [], StringComparer.Ordinal)
            && ((seated.ToolSources is null && wanted.ToolSources is null)
                || (seated.ToolSources is not null && wanted.ToolSources is not null && seated.ToolSources.SequenceEqual(wanted.ToolSources, StringComparer.Ordinal)))
            && string.Equals(seated.MemoryScopeKey, wanted.MemoryScopeKey, StringComparison.Ordinal);
    }

    private static List<string> CollectValidatedToolSources(
        SoftwareScreenSpec app, AppAgent agent, IReadOnlyDictionary<string, string>? boundSlots, string? brainId)
    {
        var hasBrain = !string.IsNullOrWhiteSpace(brainId);
        var sources = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (boundSlots is { Count: > 0 })
        {
            foreach (var slot in app.Slots ?? [])
            {
                if (slot is null || string.IsNullOrWhiteSpace(slot.Name)
                    || !boundSlots.TryGetValue(slot.Name, out var canonical) || string.IsNullOrWhiteSpace(canonical)) { continue; }
                var validated = hasBrain ? AppAgentToolSourcePolicy.ValidateSameBrain(canonical, brainId!) : AppAgentToolSourcePolicy.ValidateKeyFormat(canonical).Key;
                if (seen.Add(validated)) { sources.Add(validated); }
            }
        }
        foreach (var source in agent.ToolSources ?? [])
        {
            var validated = hasBrain ? AppAgentToolSourcePolicy.ValidateSameBrain(source, brainId!) : AppAgentToolSourcePolicy.ValidateKeyFormat(source).Key;
            if (seen.Add(validated)) { sources.Add(validated); }
        }
        return sources;
    }

    private static string? ResolveMemoryScopeKey(MemoryScope scope, string? appId)
    {
        if (scope != MemoryScope.IsolatedBotScope) { return null; }
        if (string.IsNullOrWhiteSpace(appId)) { throw new InvalidOperationException("IsolatedBotScope requires a specialist appId to root memory at memory/bots/{appId}."); }
        return IntoChat.Sdk.Memory.MemoryScope.Agent(appId).ToString();
    }

    private static string NormalizeAppId(string appId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        var normalized = appId.Trim().ToLowerInvariant();
        var chars = new char[normalized.Length];
        for (var i = 0; i < normalized.Length; i++)
        {
            var ch = normalized[i];
            chars[i] = char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-';
        }
        var cleaned = new string(chars).Trim('-');
        return cleaned.Length == 0 ? throw new ArgumentException("App id must contain at least one alphanumeric character.", nameof(appId)) : cleaned;
    }
}
