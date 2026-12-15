using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps.Agents;

/// <summary>
/// Pure policy for pure-data custom specialist bots: dedicated <c>agent-{appId}</c> conversation/agent identity,
/// normalized <c>@handle</c> validation and uniqueness, <see cref="MemoryScope.IsolatedBotScope"/> confinement,
/// the universal <see cref="AgentDefinition"/> projection, and seating equivalence.
/// </summary>
public static class AgentAppPolicy
{
    public const string ConversationPrefix = "agent-";

    /// <summary>Returns the dedicated conversation ID for an agent app, disjoint from Ino's session IDs.</summary>
    public static ConversationId ConversationOf(string appId)
        => ConversationId.Parse(ConversationPrefix + NormalizeAppId(appId));

    /// <summary>Returns the seated agent ID for an agent app.</summary>
    public static string AgentIdOf(string appId)
        => ConversationPrefix + NormalizeAppId(appId);

    /// <summary>Extracts the normalized specialist app ID from an <c>agent-{appId}</c> conversation ID.</summary>
    public static bool TryAppIdOf(string? conversationId, out string appId)
    {
        appId = string.Empty;
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return false;
        }

        var trimmed = conversationId.Trim();
        if (!trimmed.StartsWith(ConversationPrefix, StringComparison.Ordinal) || trimmed.Length <= ConversationPrefix.Length)
        {
            return false;
        }

        var candidate = trimmed[ConversationPrefix.Length..];
        if (candidate.Contains('/', StringComparison.Ordinal) || candidate.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            appId = NormalizeAppId(candidate);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Normalizes and validates a specialist <c>@handle</c> (enforcing syntax and rejecting reserved <c>@ino</c>).</summary>
    public static string NormalizeHandle(string? rawHandle)
        => AppAgentHandle.Normalize(rawHandle);

    /// <summary>Attempts to normalize and validate a specialist <c>@handle</c>.</summary>
    public static bool TryNormalizeHandle(string? rawHandle, out string normalized, out string? error)
        => AppAgentHandle.TryNormalize(rawHandle, out normalized, out error);

    /// <summary>
    /// Projects an agent app's manifest and bound connection slots into a universal <see cref="AgentDefinition"/>: component
    /// operations, its own contexts and memory scope, its persona plus the shared tool guide, and tool sources from every
    /// declared and bound slot plus the explicit <see cref="AppAgent.ToolSources"/> keys. The callable contract surface is
    /// derived per turn from the live brain catalog for the stamped caller, never stored on the definition.
    /// </summary>
    public static AgentDefinition Definition(AppManifest app, IReadOnlyDictionary<string, string>? boundSlots, string? appId = null, string? brainId = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        var agent = app.Agent ?? throw new InvalidOperationException("App manifest does not declare an agent.");

        if (!Enum.IsDefined(agent.MemoryScope))
        {
            throw new InvalidOperationException($"Unsupported specialist memory scope '{agent.MemoryScope}'.");
        }

        string? normalizedHandle = null;
        if (agent.Handle is not null)
        {
            normalizedHandle = AppAgentHandle.Normalize(agent.Handle);
        }

        var hasBrain = !string.IsNullOrWhiteSpace(brainId);
        var sources = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (boundSlots is { Count: > 0 })
        {
            foreach (var slot in app.Slots ?? [])
            {
                if (slot is null || string.IsNullOrWhiteSpace(slot.Name))
                {
                    continue;
                }

                if (boundSlots.TryGetValue(slot.Name, out var canonicalKey)
                    && !string.IsNullOrWhiteSpace(canonicalKey))
                {
                    var validated = hasBrain
                        ? AppAgentToolSourcePolicy.ValidateSameBrain(canonicalKey, brainId!)
                        : AppAgentToolSourcePolicy.ValidateKeyFormat(canonicalKey).Key;
                    if (seen.Add(validated))
                    {
                        sources.Add(validated);
                    }
                }
            }
        }

        if (agent.ToolSources is { Length: > 0 } directSources)
        {
            foreach (var source in directSources)
            {
                var validated = hasBrain
                    ? AppAgentToolSourcePolicy.ValidateSameBrain(source, brainId!)
                    : AppAgentToolSourcePolicy.ValidateKeyFormat(source).Key;
                if (seen.Add(validated))
                {
                    sources.Add(validated);
                }
            }
        }

        string? memoryScopeKey = null;
        if (agent.MemoryScope == MemoryScope.IsolatedBotScope)
        {
            if (string.IsNullOrWhiteSpace(appId))
            {
                throw new InvalidOperationException("IsolatedBotScope requires a specialist appId to root memory at memory/bots/{appId}.");
            }

            memoryScopeKey = IntoChat.OS.Modules.AI.Memory.MemoryScope.Agent(appId).ToString();
        }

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

    /// <summary>Returns true when two <see cref="AgentDefinition"/> values produce the same conversation seat.</summary>
    public static bool SameSeat(AgentDefinition? seated, AgentDefinition wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (seated is null)
        {
            return false;
        }

        return string.Equals(seated.DisplayName, wanted.DisplayName, StringComparison.Ordinal)
            && string.Equals(seated.Description, wanted.Description, StringComparison.Ordinal)
            && string.Equals(seated.Instructions, wanted.Instructions, StringComparison.Ordinal)
            && string.Equals(seated.Handle, wanted.Handle, StringComparison.Ordinal)
            && Equals(seated.Model, wanted.Model)
            && seated.IncludeComponentOperations == wanted.IncludeComponentOperations
            && (seated.Contexts ?? []).SequenceEqual(wanted.Contexts ?? [], StringComparer.Ordinal)
            && SameToolSources(seated.ToolSources, wanted.ToolSources)
            && string.Equals(seated.MemoryScopeKey, wanted.MemoryScopeKey, StringComparison.Ordinal);
    }

    private static bool SameToolSources(string[]? left, string[]? right)
        => (left is null && right is null)
            || (left is not null && right is not null && left.SequenceEqual(right, StringComparer.Ordinal));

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
        if (cleaned.Length == 0)
        {
            throw new ArgumentException("App id must contain at least one alphanumeric character.", nameof(appId));
        }
        return cleaned;
    }
}
