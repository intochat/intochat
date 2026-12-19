using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Screens;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.Flutter.Conversations;

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class RoomSafeAttribute : Attribute;

public static partial class SharedRoomAgentPolicy
{
    public const string DefaultRoomAgentId = "room-ino";
    public const string DefaultRoomDisplayName = "@Ino · Room only";
    public const string RoomListPinnedAppsToolName = "room_list_pinned_apps";
    public const string RoomActToolName = "room_act";
    public const int MaxSquadHandoffDepth = 3;

    public static readonly SenderIdentity RoomAgentSender = new(DefaultRoomAgentId, DefaultRoomDisplayName, SenderKind.Agent, RoomScoped: true);

    private static readonly string[] HostPrivatePrefixes =
    [
        "os.", "identity.", "social.", "component.", "synapse.", "flow.", "runtime.",
        "system.", "postgres.", "storage.", "device.", "mcp.", "ai.", "auth.",
    ];

    private static readonly HashSet<string> HostPrivateScreenTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "files", "app.files", "ino", "app.ino", "chat.workspace", "settings", "app.settings",
        "tasks", "app.tasks", "engineer", "app.engineer", "creator", "app.creator",
        "friends", "app.friends", "devui", "app.devui", "orleans", "app.orleans",
        "aspire", "app.aspire", "approvals", "flows", "vault", "secrets",
    };

    private static readonly HashSet<string> HostPrivateCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Developer", "Intelligence",
    };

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

    private static bool TryGetHostPrivateCategory(Type screenClass, out string? category)
    {
        foreach (var attr in screenClass.GetCustomAttributesData())
        {
            if (!string.Equals(attr.AttributeType.Name, "ScreenAttribute", StringComparison.Ordinal)) { continue; }
            foreach (var named in attr.NamedArguments)
            {
                if (string.Equals(named.MemberName, "Category", StringComparison.Ordinal)
                    && named.TypedValue.Value is string value
                    && IsHostPrivateCategory(value))
                {
                    category = value;
                    return true;
                }
            }
        }
        category = null;
        return false;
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

    public static bool IsRoomSafeContract(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.IsDefined(typeof(RoomSafeAttribute), inherit: false);
    }
}
