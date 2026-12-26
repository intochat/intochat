using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Neurons;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using SenderIdentity = IntoChat.Sdk.AI.Agents.SenderIdentity;
using SenderKind = IntoChat.Sdk.AI.Agents.SenderKind;

namespace IntoChat.Sdk.AI.Agents;

public static partial class SharedRoomAgentPolicy
{
    public const string DefaultRoomAgentId = "room-ino";
    public const string DefaultRoomDisplayName = "@Ino · Room only";
    public const string RoomListPinnedAppsToolName = "room_list_pinned_apps";
    public const string RoomActToolName = "room_act";
    public const int MaxSquadHandoffDepth = 3;

    public static readonly SenderIdentity RoomAgentSender = new(DefaultRoomAgentId, DefaultRoomDisplayName, SenderKind.Agent, RoomScoped: true);

    private const string RoomPersona = """
        You are @Ino · Room only, a shared AI assistant scoped strictly to this room ({room}).
        You can only see messages and pinned shareable mini-apps inside this room.
        You have zero access to any participant's private brain, personal files, private memory, settings, or secrets.
        Each human message carries an authenticated speaker name — always address participants accurately and never confuse speakers.
        Be concise, helpful, and collaborative for everyone in the room.
        """;

    private static readonly string[] HostPrivatePrefixes =
    [
        "os.", "identity.", "social.", "component.", "synapse.", "flow.", "runtime.",
        "system.", "postgres.", "storage.", "device.", "mcp.", "ai.", "auth.", "chat.",
    ];

    private static readonly HashSet<string> HostPrivateScreenTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "files", "app.files", "ino", "app.ino", "chat.workspace", "chat.shelf", "settings", "app.settings",
        "tasks", "app.tasks", "engineer", "app.engineer", "creator", "app.creator",
        "friends", "app.friends", "devui", "app.devui", "orleans", "app.orleans",
        "aspire", "app.aspire", "approvals", "flows", "vault", "secrets",
    };

    private static readonly HashSet<string> HostPrivateCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Developer", "Intelligence",
    };

    [GeneratedRegex(@"(?:^|[\s(\[""',:;])@([a-zA-Z0-9][a-zA-Z0-9._-]{0,63})(?=$|[\s,.:;!?)\]\""'])", RegexOptions.CultureInvariant)]
    private static partial Regex MentionPattern();

    public static bool IsHostPrivateScreenType(string screenType)
        => HostPrivateScreenTypes.Contains(screenType)
            || HostPrivatePrefixes.Any(prefix => screenType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    public static bool IsHostPrivateCategory(string? category)
        => !string.IsNullOrWhiteSpace(category) && HostPrivateCategories.Contains(category);

    public static void ValidateShareableScreenClass(string screenType, Type? screenClass, string? contextLabel = null)
    {
        var normalizedType = (screenType ?? string.Empty).Trim();
        var appPrefixedType = normalizedType.Contains('.', StringComparison.Ordinal) ? normalizedType : "app." + normalizedType;
        var suffix = string.IsNullOrWhiteSpace(contextLabel) ? string.Empty : $" in {contextLabel}";
        if (string.IsNullOrWhiteSpace(normalizedType) || IsHostPrivateScreenType(normalizedType) || IsHostPrivateScreenType(appPrefixedType))
        { throw new UnauthorizedAccessException($"Screen type '{normalizedType}' is host-private and denied{suffix}."); }
        if (screenClass is null || !typeof(IScreen).IsAssignableFrom(screenClass))
        { throw new UnauthorizedAccessException($"Screen type '{normalizedType}' is not a registered shareable screen{suffix}."); }
        if (!screenClass.IsDefined(typeof(ShareableAttribute), inherit: false))
        { throw new UnauthorizedAccessException($"Screen type '{normalizedType}' is not marked [Shareable]{suffix}."); }
        if (screenClass.IsDefined(typeof(InternalAttribute), inherit: false))
        { throw new UnauthorizedAccessException($"Screen type '{normalizedType}' is internal and denied{suffix}."); }
        if (TryGetHostPrivateCategory(screenClass, out var category))
        { throw new UnauthorizedAccessException($"Screen type '{normalizedType}' (category '{category}') is host-private and denied{suffix}."); }
    }

    public static void ValidateRoomSafeScreenSignal(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        Type screenClass,
        string signalAlias)
    {
        ArgumentNullException.ThrowIfNull(screenClass);
        if (string.IsNullOrWhiteSpace(signalAlias)) { throw new UnauthorizedAccessException("room_act requires a non-empty signal name."); }
        var normalized = signalAlias.Trim();
        var match = FindOnHandler(screenClass, normalized)
            ?? throw new UnauthorizedAccessException($"Signal '{normalized}' is not a declared [RoomSafe] handler on '{screenClass.Name}'.");
        if (HasPersonOnlyAttribute(match.Method) || HasPersonOnlyAttribute(match.SignalType))
        { throw new UnauthorizedAccessException($"Signal '{normalized}' on '{screenClass.Name}' is [PersonOnly] and cannot be invoked by room @Ino."); }
        if (!match.Method.IsDefined(typeof(RoomSafeAttribute), inherit: false) && !match.SignalType.IsDefined(typeof(RoomSafeAttribute), inherit: false))
        { throw new UnauthorizedAccessException($"Signal '{normalized}' on '{screenClass.Name}' is not marked [RoomSafe] and cannot be invoked by room @Ino."); }
    }

    public static bool IsRoomSafeContract(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.IsDefined(typeof(RoomSafeAttribute), inherit: false);
    }

    public static string[] ExtractMentions(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return []; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (Match match in MentionPattern().Matches(text))
        {
            var handle = match.Groups[1].Value;
            if (seen.Add(handle)) { result.Add(handle); }
        }
        return [.. result];
    }

    public static bool IsMentioned(string? text, string agentId = DefaultRoomAgentId)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(agentId)) { return false; }
        foreach (var mention in ExtractMentions(text))
        {
            if (string.Equals(mention, agentId, StringComparison.OrdinalIgnoreCase)) { return true; }
            if (string.Equals(agentId, DefaultRoomAgentId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(mention, "ino", StringComparison.OrdinalIgnoreCase))
            { return true; }
        }
        return false;
    }

    public static AgentDefinition CreateRoomAgent(string? roomTitle = null, ModelSelection? model = null)
    {
        var label = string.IsNullOrWhiteSpace(roomTitle) ? "this room" : roomTitle.Trim();
        return new AgentDefinition
        {
            DisplayName = DefaultRoomDisplayName,
            Description = "Room-scoped assistant with access only to this room.",
            Instructions = RoomPersona.Replace("{room}", label, StringComparison.Ordinal).Trim(),
            Model = model,
            Contexts = [],
            IncludeComponentOperations = false,
            ToolSources = null,
        };
    }

    public static AgentDefinition Confine(AgentDefinition definition, string? roomTitle = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var label = string.IsNullOrWhiteSpace(roomTitle) ? "this room" : roomTitle.Trim();
        var isolationPrefix = RoomPersona.Replace("{room}", label, StringComparison.Ordinal).Trim();
        var instructions = string.IsNullOrWhiteSpace(definition.Instructions)
            ? isolationPrefix
            : definition.Instructions.Contains("zero access to any participant's private brain", StringComparison.OrdinalIgnoreCase)
                ? definition.Instructions
                : isolationPrefix + "\n\n" + definition.Instructions;
        return definition with
        {
            Instructions = instructions,
            Contexts = [],
            IncludeComponentOperations = false,
            ToolSources = null,
            MemoryScopeKey = null,
        };
    }

    public static void AssertConfined(AgentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Contexts.Length != 0 || definition.IncludeComponentOperations || definition.ToolSources is not null || definition.MemoryScopeKey is not null)
        {
            throw new InvalidOperationException("SharedRoomAgentPolicy violated private-brain isolation invariants.");
        }
    }

    private static bool TryGetHostPrivateCategory(Type screenClass, out string? category)
    {
        foreach (var attr in screenClass.GetCustomAttributesData())
        {
            if (!string.Equals(attr.AttributeType.Name, "ScreenAttribute", StringComparison.Ordinal)) { continue; }
            foreach (var named in attr.NamedArguments)
            {
                if (string.Equals(named.MemberName, "Category", StringComparison.Ordinal) && named.TypedValue.Value is string value && IsHostPrivateCategory(value))
                {
                    category = value;
                    return true;
                }
            }
        }
        category = null;
        return false;
    }

    private static (MethodInfo Method, Type SignalType)? FindOnHandler(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        Type screenClass,
        string normalizedAlias)
    {
        foreach (var method in screenClass.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (!method.IsDefined(typeof(OnAttribute), inherit: true)) { continue; }
            var parameters = method.GetParameters();
            if (parameters.Length != 1) { continue; }
            var signalType = parameters[0].ParameterType;
            var alias = signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signalType.Name;
            if (string.Equals(alias, normalizedAlias, StringComparison.Ordinal)) { return (method, signalType); }
        }
        return null;
    }

    private static bool HasPersonOnlyAttribute(MemberInfo member)
        => member.GetCustomAttributes(inherit: true)
            .Any(static attr => string.Equals(attr.GetType().Name, "PersonOnlyAttribute", StringComparison.Ordinal));
}
