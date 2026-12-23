using System.Buffers;
using System.Security.Cryptography;
using IntoChat.Components;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Modules.Apps.Spaces;

[GenerateSerializer, Alias("spaces.state")]
internal sealed record SpaceState
{
    [Id(0)] public bool Bootstrapped { get; init; }
    [Id(1)] public string SpaceId { get; init; } = ISpace.DefaultKey;
    [Id(2)] public string Title { get; init; } = "IntoChat Space";
    [Id(3)] public string Icon { get; init; } = "sparkles";
    [Id(4)] public string AccentHex { get; init; } = "#1F5EFF";
    [Id(5)] public string HostBrainId { get; init; } = string.Empty;
    [Id(6)] public long Revision { get; init; }
    [Id(7)] public SpaceCategoryDto[] Categories { get; init; } = [];
    [Id(8)] public SpaceChannelDto[] Channels { get; init; } = [];
    [Id(9)] public SpaceMemberDto[] Members { get; init; } = [];
    [Id(10)] public string? DefaultChannelId { get; init; }
    [Id(11)] public CrystallizedThreadSkillDto[] CrystallizedSkills { get; init; } = [];
    [Id(12)] public byte[] InviteSigningSecret { get; init; } = [];
}

internal static partial class SpaceAggregate
{
    public const string GeneralCategoryId = "cat-general";
    public const string EngineeringCategoryId = "cat-engineering";
    public const string VoiceLoungesCategoryId = "cat-voice";
    public const string DefaultAccentHex = "#1F5EFF";
    public const string DefaultIcon = "sparkles";

    private static readonly SearchValues<char> SlugAsciiAllowed = SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789");

    public static string Slugify(string raw, string fallback = "general")
    {
        if (string.IsNullOrWhiteSpace(raw)) { return fallback; }
        Span<char> buffer = stackalloc char[48];
        var len = 0;
        var pendingDash = false;
        foreach (var ch in raw.AsSpan().Trim())
        {
            var lower = char.ToLowerInvariant(ch);
            if (SlugAsciiAllowed.Contains(lower))
            {
                if (pendingDash && len > 0 && len < 48) { buffer[len++] = '-'; }
                pendingDash = false;
                if (len >= 48) { break; }
                buffer[len++] = lower;
            }
            else if (len > 0)
            {
                pendingDash = true;
            }
        }

        while (len > 0 && buffer[len - 1] == '-') { len--; }
        return len == 0 ? fallback : new string(buffer[..len]);
    }

    public static string BuildBackingNeuronKey(string spaceId, string channelSlug, SpaceChannelKind kind)
    {
        var stem = $"space-{Slugify(spaceId, ISpace.DefaultKey)}-{Slugify(channelSlug, "channel")}";
        return kind switch
        {
            SpaceChannelKind.Text => $"conversations/{stem}",
            SpaceChannelKind.Feed => $"social.posts/{stem}",
            SpaceChannelKind.VoiceStage => $"calls/{stem}",
            SpaceChannelKind.AgentOps => $"conversations/{stem}-ops",
            SpaceChannelKind.MediaVault => $"conversations/{stem}-vault",
            _ => $"conversations/{stem}",
        };
    }

    public static string ConversationThreadIdOf(SpaceChannelDto channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        const string prefix = "conversations/";
        return channel.BackingNeuronKey.StartsWith(prefix, StringComparison.Ordinal)
            ? channel.BackingNeuronKey[prefix.Length..]
            : channel.BackingNeuronKey;
    }

    public static string PostsNeuronKeyOf(SpaceChannelDto channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        const string prefix = "social.posts/";
        return channel.BackingNeuronKey.StartsWith(prefix, StringComparison.Ordinal)
            ? channel.BackingNeuronKey[prefix.Length..]
            : channel.BackingNeuronKey;
    }

    public static string CallRoomKeyOf(SpaceChannelDto channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        const string prefix = "calls/";
        return channel.BackingNeuronKey.StartsWith(prefix, StringComparison.Ordinal)
            ? channel.BackingNeuronKey[prefix.Length..]
            : channel.BackingNeuronKey;
    }

    public static bool HasAtLeastRole(SpaceRole actual, SpaceRole minimum) => (int)actual >= (int)minimum;
    public static IntoChat.Access.AccessRole ToAccessRole(SpaceRole role) => role >= SpaceRole.Member ? IntoChat.Access.AccessRole.Editor : IntoChat.Access.AccessRole.Viewer;

    public static SpaceRole ResolveRole(SpaceState state, string callerAccount, bool isHostOwner)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (isHostOwner) { return SpaceRole.Owner; }
        if (string.IsNullOrWhiteSpace(callerAccount)) { throw new UnauthorizedAccessException("Caller does not hold membership in this Space."); }
        var member = state.Members.FirstOrDefault(m => string.Equals(m.Account.Value, callerAccount.Trim(), StringComparison.OrdinalIgnoreCase));
        return member?.Role ?? throw new UnauthorizedAccessException($"Account '{callerAccount}' is not a member of Space '{state.SpaceId}'.");
    }

    public static void RequirePermission(SpaceState state, string callerAccount, bool isHostOwner, SpaceRole minimumRole, string operation)
    {
        var actual = ResolveRole(state, callerAccount, isHostOwner);
        if (!HasAtLeastRole(actual, minimumRole))
        {
            throw new UnauthorizedAccessException($"Operation '{operation}' in Space '{state.SpaceId}' requires at least '{minimumRole}' role (current: '{actual}').");
        }
    }

    public static SpaceState EnsureBootstrapped(
        SpaceState state,
        string spaceId,
        string hostBrainId,
        string ownerAccount,
        string ownerDisplayName,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Bootstrapped)
        {
            return state.InviteSigningSecret.Length >= 32 ? state : state with { InviteSigningSecret = RandomNumberGenerator.GetBytes(32) };
        }

        var cleanSpaceId = Slugify(spaceId, ISpace.DefaultKey);
        var defaultTitle = string.Equals(cleanSpaceId, ISpace.DefaultKey, StringComparison.OrdinalIgnoreCase) ? "Core Space" : ToTitleCase(cleanSpaceId);
        var cleanOwner = string.IsNullOrWhiteSpace(ownerAccount) ? hostBrainId : ownerAccount.Trim();
        var cleanOwnerDisplay = string.IsNullOrWhiteSpace(ownerDisplayName) ? cleanOwner : ownerDisplayName.Trim();

        return state with
        {
            Bootstrapped = true,
            SpaceId = cleanSpaceId,
            Title = defaultTitle,
            Icon = DefaultIcon,
            AccentHex = DefaultAccentHex,
            HostBrainId = hostBrainId,
            Revision = Math.Max(1, state.Revision + 1),
            Categories = DefaultCategories(),
            Channels = DefaultChannels(cleanSpaceId),
            Members = [new(new AccountId(cleanOwner), cleanOwnerDisplay, SpaceRole.Owner, now, IsAgent: false), new(new AccountId("agent:ino"), "Ino", SpaceRole.Builder, now, IsAgent: true)],
            DefaultChannelId = "general",
            InviteSigningSecret = state.InviteSigningSecret.Length >= 32 ? state.InviteSigningSecret : RandomNumberGenerator.GetBytes(32),
        };
    }

    public static SpaceSnapshotDto ToSnapshot(SpaceState state) => new(
        state.SpaceId, state.Title, state.Icon, state.AccentHex, state.HostBrainId,
        state.Revision, state.Categories, state.Channels, state.Members, state.DefaultChannelId);

    public static SpaceSummaryDto ToSummary(SpaceSnapshotDto snapshot, int unreadCount = 0, int mentionCount = 0) => new(
        snapshot.SpaceId, snapshot.Title, snapshot.Icon, snapshot.AccentHex, snapshot.HostBrainId,
        snapshot.Members.Length, unreadCount + snapshot.Channels.Sum(static c => Math.Max(0, c.UnreadCount)),
        mentionCount, snapshot.Channels.Any(static c => c.ActiveVoiceCount > 0));

    private static SpaceCategoryDto[] DefaultCategories() =>
    [
        new(GeneralCategoryId, "General", 0),
        new(EngineeringCategoryId, "Engineering", 1),
        new(VoiceLoungesCategoryId, "Voice Lounges", 2),
    ];

    private static SpaceChannelDto[] DefaultChannels(string cleanSpaceId) =>
    [
        new("general", GeneralCategoryId, "general", SpaceChannelKind.Text, BuildBackingNeuronKey(cleanSpaceId, "general", SpaceChannelKind.Text), 0, Topic: "Team discussion, sub-threads, and @Ino collaboration"),
        new("announcements", GeneralCategoryId, "announcements", SpaceChannelKind.Feed, BuildBackingNeuronKey(cleanSpaceId, "announcements", SpaceChannelKind.Feed), 1, Topic: "Rich updates, releases, and shared mini-apps"),
        new("media-vault", GeneralCategoryId, "media-vault", SpaceChannelKind.MediaVault, BuildBackingNeuronKey(cleanSpaceId, "media-vault", SpaceChannelKind.MediaVault), 2, Topic: "Shared designs, renders, and CAS assets"),
        new("architecture", EngineeringCategoryId, "architecture", SpaceChannelKind.Text, BuildBackingNeuronKey(cleanSpaceId, "architecture", SpaceChannelKind.Text), 0, Topic: "Specs, PR diffs, and crystallized .intochatskill cards"),
        new("agent-ops", EngineeringCategoryId, "agent-ops", SpaceChannelKind.AgentOps, BuildBackingNeuronKey(cleanSpaceId, "agent-ops", SpaceChannelKind.AgentOps), 1, Topic: "CI runs, devslots, and autonomous agent telemetry"),
        new("pairing-lounge", VoiceLoungesCategoryId, "Pairing Lounge", SpaceChannelKind.VoiceStage, BuildBackingNeuronKey(cleanSpaceId, "pairing-lounge", SpaceChannelKind.VoiceStage), 0, Topic: "Always-on LiveKit voice & 60fps screen-share stage"),
    ];

    private static string ToTitleCase(string slug)
    {
        var parts = slug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "Space" : string.Join(' ', parts.Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
