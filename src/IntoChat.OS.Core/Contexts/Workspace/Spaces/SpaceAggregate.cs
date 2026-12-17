using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DigitalBrain.Access;
using DigitalBrain.Components;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps.Spaces;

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

/// <summary>
/// Pure, I/O-free domain aggregate for IntoChat Spaces: category &amp; channel trees,
/// backing neuron key derivations (<c>conversations/</c>, <c>social.posts/</c>, <c>calls/</c>),
/// hierarchical role permissions (<c>Owner &gt; Admin &gt; Builder &gt; Member &gt; Guest</c>),
/// and idempotent first-activation bootstrap.
/// </summary>
internal static partial class SpaceAggregate
{
    public const string GeneralCategoryId = "cat-general";
    public const string EngineeringCategoryId = "cat-engineering";
    public const string VoiceLoungesCategoryId = "cat-voice";

    public const string DefaultAccentHex = "#1F5EFF";
    public const string DefaultIcon = "sparkles";

    [GeneratedRegex(@"[^a-z0-9-]+", RegexOptions.CultureInvariant)]
    private static partial Regex SlugSanitizer();

    public static string Slugify(string raw, string fallback = "general")
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var lower = raw.Trim().ToLowerInvariant().Replace(' ', '-').Replace('_', '-');
        var clean = SlugSanitizer().Replace(lower, "-").Trim('-');
        while (clean.Contains("--", StringComparison.Ordinal))
        {
            clean = clean.Replace("--", "-", StringComparison.Ordinal);
        }

        if (clean.Length == 0)
        {
            return fallback;
        }

        return clean.Length <= 48 ? clean : clean[..48].TrimEnd('-');
    }

    public static string BuildBackingNeuronKey(string spaceId, string channelSlug, SpaceChannelKind kind)
    {
        var cleanSpace = Slugify(spaceId, ISpace.DefaultKey);
        var cleanSlug = Slugify(channelSlug, "channel");
        var stem = $"space-{cleanSpace}-{cleanSlug}";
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

    public static Role ToOfferRole(SpaceRole role)
        => role >= SpaceRole.Member ? Role.Editor : Role.Viewer;

    public static SpaceRole ResolveRole(SpaceState state, string callerAccount, bool isHostOwner)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (isHostOwner)
        {
            return SpaceRole.Owner;
        }

        if (string.IsNullOrWhiteSpace(callerAccount))
        {
            throw new UnauthorizedAccessException("Caller does not hold membership in this Space.");
        }

        var member = state.Members.FirstOrDefault(m =>
            string.Equals(m.Account.Value, callerAccount.Trim(), StringComparison.OrdinalIgnoreCase));
        if (member is null)
        {
            throw new UnauthorizedAccessException($"Account '{callerAccount}' is not a member of Space '{state.SpaceId}'.");
        }

        return member.Role;
    }

    public static void RequirePermission(SpaceState state, string callerAccount, bool isHostOwner, SpaceRole minimumRole, string operation)
    {
        var actual = ResolveRole(state, callerAccount, isHostOwner);
        if (!HasAtLeastRole(actual, minimumRole))
        {
            throw new UnauthorizedAccessException(
                $"Operation '{operation}' in Space '{state.SpaceId}' requires at least '{minimumRole}' role (current: '{actual}').");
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
            return state.InviteSigningSecret.Length >= 32
                ? state
                : state with { InviteSigningSecret = RandomNumberGenerator.GetBytes(32) };
        }

        var cleanSpaceId = Slugify(spaceId, ISpace.DefaultKey);
        var defaultTitle = string.Equals(cleanSpaceId, ISpace.DefaultKey, StringComparison.OrdinalIgnoreCase)
            ? "Core Space"
            : ToTitleCase(cleanSpaceId);

        SpaceCategoryDto[] categories =
        [
            new(GeneralCategoryId, "General", 0),
            new(EngineeringCategoryId, "Engineering", 1),
            new(VoiceLoungesCategoryId, "Voice Lounges", 2),
        ];

        SpaceChannelDto[] channels =
        [
            new("general", GeneralCategoryId, "general", SpaceChannelKind.Text,
                BuildBackingNeuronKey(cleanSpaceId, "general", SpaceChannelKind.Text), 0,
                Topic: "Team discussion, sub-threads, and @Ino collaboration"),
            new("announcements", GeneralCategoryId, "announcements", SpaceChannelKind.Feed,
                BuildBackingNeuronKey(cleanSpaceId, "announcements", SpaceChannelKind.Feed), 1,
                Topic: "Rich updates, releases, and shared mini-apps"),
            new("media-vault", GeneralCategoryId, "media-vault", SpaceChannelKind.MediaVault,
                BuildBackingNeuronKey(cleanSpaceId, "media-vault", SpaceChannelKind.MediaVault), 2,
                Topic: "Shared designs, renders, and CAS assets"),
            new("architecture", EngineeringCategoryId, "architecture", SpaceChannelKind.Text,
                BuildBackingNeuronKey(cleanSpaceId, "architecture", SpaceChannelKind.Text), 0,
                Topic: "Specs, PR diffs, and crystallized .intochatskill cards"),
            new("agent-ops", EngineeringCategoryId, "agent-ops", SpaceChannelKind.AgentOps,
                BuildBackingNeuronKey(cleanSpaceId, "agent-ops", SpaceChannelKind.AgentOps), 1,
                Topic: "CI runs, devslots, and autonomous agent telemetry"),
            new("pairing-lounge", VoiceLoungesCategoryId, "Pairing Lounge", SpaceChannelKind.VoiceStage,
                BuildBackingNeuronKey(cleanSpaceId, "pairing-lounge", SpaceChannelKind.VoiceStage), 0,
                Topic: "Always-on LiveKit voice & 60fps screen-share stage"),
        ];

        var cleanOwner = string.IsNullOrWhiteSpace(ownerAccount) ? hostBrainId : ownerAccount.Trim();
        var cleanOwnerDisplay = string.IsNullOrWhiteSpace(ownerDisplayName) ? cleanOwner : ownerDisplayName.Trim();
        SpaceMemberDto[] members =
        [
            new(new AccountId(cleanOwner), cleanOwnerDisplay, SpaceRole.Owner, now, IsAgent: false),
            new(new AccountId("agent:ino"), "Ino", SpaceRole.Builder, now, IsAgent: true),
        ];

        return state with
        {
            Bootstrapped = true,
            SpaceId = cleanSpaceId,
            Title = defaultTitle,
            Icon = DefaultIcon,
            AccentHex = DefaultAccentHex,
            HostBrainId = hostBrainId,
            Revision = Math.Max(1, state.Revision + 1),
            Categories = categories,
            Channels = channels,
            Members = members,
            DefaultChannelId = "general",
            InviteSigningSecret = state.InviteSigningSecret.Length >= 32
                ? state.InviteSigningSecret
                : RandomNumberGenerator.GetBytes(32),
        };
    }

    public static SpaceState Configure(SpaceState state, string title, string? icon, string? accentHex)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var cleanTitle = title.Trim();
        if (cleanTitle.Length > 80)
        {
            throw new ArgumentOutOfRangeException(nameof(title), "Space title cannot exceed 80 characters.");
        }

        var nextIcon = string.IsNullOrWhiteSpace(icon) ? state.Icon : icon.Trim();
        var nextAccent = NormalizeHex(accentHex) ?? state.AccentHex;
        return state with
        {
            Title = cleanTitle,
            Icon = nextIcon,
            AccentHex = nextAccent,
            Revision = state.Revision + 1,
        };
    }

    public static (SpaceState Next, SpaceCategoryDto Category) UpsertCategory(
        SpaceState state,
        string title,
        string? categoryId,
        int? order)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var cleanTitle = title.Trim();
        var resolvedId = string.IsNullOrWhiteSpace(categoryId)
            ? "cat-" + Slugify(cleanTitle, "section")
            : Slugify(categoryId, "cat-section");

        var list = state.Categories.ToList();
        var existingIdx = list.FindIndex(c => string.Equals(c.CategoryId, resolvedId, StringComparison.OrdinalIgnoreCase));
        SpaceCategoryDto category;
        if (existingIdx >= 0)
        {
            var prev = list[existingIdx];
            category = prev with { Title = cleanTitle, Order = order ?? prev.Order };
            list[existingIdx] = category;
        }
        else
        {
            var nextOrder = order ?? (list.Count == 0 ? 0 : list.Max(static c => c.Order) + 1);
            category = new SpaceCategoryDto(resolvedId, cleanTitle, nextOrder);
            list.Add(category);
        }

        var ordered = list.OrderBy(static c => c.Order).ThenBy(static c => c.CategoryId, StringComparer.Ordinal).ToArray();
        return (state with { Categories = ordered, Revision = state.Revision + 1 }, category);
    }

    public static (SpaceState Next, SpaceChannelDto Channel) CreateChannel(
        SpaceState state,
        string name,
        SpaceChannelKind kind,
        string? categoryId,
        string? topic)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var slug = Slugify(name, "channel");
        var displayName = kind == SpaceChannelKind.VoiceStage ? name.Trim() : slug;
        var targetCategory = !string.IsNullOrWhiteSpace(categoryId)
            && state.Categories.Any(c => string.Equals(c.CategoryId, categoryId.Trim(), StringComparison.OrdinalIgnoreCase))
            ? state.Categories.First(c => string.Equals(c.CategoryId, categoryId.Trim(), StringComparison.OrdinalIgnoreCase)).CategoryId
            : (kind == SpaceChannelKind.VoiceStage && state.Categories.Any(static c => c.CategoryId == VoiceLoungesCategoryId)
                ? VoiceLoungesCategoryId
                : (state.Categories.FirstOrDefault()?.CategoryId ?? GeneralCategoryId));

        var uniqueId = slug;
        var existingIds = state.Channels.Select(static c => c.ChannelId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 2; !existingIds.Add(uniqueId); n++)
        {
            uniqueId = $"{slug}-{n}";
        }

        var backingKey = BuildBackingNeuronKey(state.SpaceId, uniqueId, kind);
        var inCat = state.Channels.Where(c => string.Equals(c.CategoryId, targetCategory, StringComparison.Ordinal)).ToArray();
        var nextOrder = inCat.Length == 0 ? 0 : inCat.Max(static c => c.Order) + 1;
        var cleanTopic = string.IsNullOrWhiteSpace(topic) ? null : topic.Trim();

        var created = new SpaceChannelDto(
            ChannelId: uniqueId,
            CategoryId: targetCategory,
            Name: displayName,
            Kind: kind,
            BackingNeuronKey: backingKey,
            Order: nextOrder,
            Topic: cleanTopic);

        SpaceChannelDto[] nextChannels = [.. state.Channels, created];
        return (state with
        {
            Channels = nextChannels,
            DefaultChannelId = state.DefaultChannelId ?? created.ChannelId,
            Revision = state.Revision + 1,
        }, created);
    }

    public static SpaceState DeleteChannel(SpaceState state, string channelId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        var clean = channelId.Trim();
        var remaining = state.Channels
            .Where(c => !string.Equals(c.ChannelId, clean, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (remaining.Length == state.Channels.Length)
        {
            throw new KeyNotFoundException($"Channel '{clean}' does not exist in Space '{state.SpaceId}'.");
        }
        if (remaining.Length == 0)
        {
            throw new InvalidOperationException("A Space must retain at least one channel.");
        }

        var nextDefault = string.Equals(state.DefaultChannelId, clean, StringComparison.OrdinalIgnoreCase)
            ? remaining[0].ChannelId
            : state.DefaultChannelId;
        return state with
        {
            Channels = remaining,
            DefaultChannelId = nextDefault,
            Revision = state.Revision + 1,
        };
    }

    public static (SpaceState Next, SpaceMemberDto Member) UpsertMember(
        SpaceState state,
        AccountId account,
        string displayName,
        SpaceRole role,
        bool isAgent,
        SpaceRole actorRole,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        if (role > actorRole)
        {
            throw new UnauthorizedAccessException($"Cannot grant role '{role}' higher than caller's role '{actorRole}'.");
        }

        var cleanAcc = new AccountId(account.Value.Trim());
        var cleanName = string.IsNullOrWhiteSpace(displayName) ? cleanAcc.Value : displayName.Trim();
        var list = state.Members.ToList();
        var idx = list.FindIndex(m => string.Equals(m.Account.Value, cleanAcc.Value, StringComparison.OrdinalIgnoreCase));
        SpaceMemberDto member;
        if (idx >= 0)
        {
            var prev = list[idx];
            if (prev.Role == SpaceRole.Owner && actorRole != SpaceRole.Owner)
            {
                throw new UnauthorizedAccessException("Only a Space Owner may modify another Owner.");
            }
            member = prev with { DisplayName = cleanName, Role = role, IsAgent = isAgent };
            list[idx] = member;
        }
        else
        {
            member = new SpaceMemberDto(cleanAcc, cleanName, role, now, isAgent);
            list.Add(member);
        }

        var ordered = list
            .OrderByDescending(static m => (int)m.Role)
            .ThenBy(static m => m.IsAgent)
            .ThenBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return (state with { Members = ordered, Revision = state.Revision + 1 }, member);
    }

    public static SpaceState RemoveMember(SpaceState state, AccountId account, SpaceRole actorRole)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var clean = account.Value.Trim();
        var target = state.Members.FirstOrDefault(m => string.Equals(m.Account.Value, clean, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Member '{clean}' was not found in Space '{state.SpaceId}'.");

        if (target.Role == SpaceRole.Owner)
        {
            var ownerCount = state.Members.Count(static m => m.Role == SpaceRole.Owner && !m.IsAgent);
            if (ownerCount <= 1)
            {
                throw new InvalidOperationException("Cannot remove the last Owner of a Space.");
            }
            if (actorRole != SpaceRole.Owner)
            {
                throw new UnauthorizedAccessException("Only an Owner may remove another Owner.");
            }
        }
        else if (target.Role >= actorRole && actorRole != SpaceRole.Owner)
        {
            throw new UnauthorizedAccessException($"Role '{actorRole}' cannot remove member with role '{target.Role}'.");
        }

        var remaining = state.Members
            .Where(m => !string.Equals(m.Account.Value, clean, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return state with { Members = remaining, Revision = state.Revision + 1 };
    }

    public static SpaceSnapshotDto ToSnapshot(SpaceState state) => new(
        SpaceId: state.SpaceId,
        Title: state.Title,
        Icon: state.Icon,
        AccentHex: state.AccentHex,
        HostBrainId: state.HostBrainId,
        Revision: state.Revision,
        Categories: state.Categories,
        Channels: state.Channels,
        Members: state.Members,
        DefaultChannelId: state.DefaultChannelId);

    public static SpaceSummaryDto ToSummary(SpaceSnapshotDto snapshot, int unreadCount = 0, int mentionCount = 0) => new(
        SpaceId: snapshot.SpaceId,
        Title: snapshot.Title,
        Icon: snapshot.Icon,
        AccentHex: snapshot.AccentHex,
        HostBrainId: snapshot.HostBrainId,
        MemberCount: snapshot.Members.Length,
        UnreadCount: unreadCount + snapshot.Channels.Sum(static c => Math.Max(0, c.UnreadCount)),
        MentionCount: mentionCount,
        HasActiveVoice: snapshot.Channels.Any(static c => c.ActiveVoiceCount > 0));

    private static string? NormalizeHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('#'))
        {
            trimmed = "#" + trimmed;
        }

        return trimmed.Length is 7 or 9 && trimmed[1..].All(Uri.IsHexDigit)
            ? trimmed.ToUpperInvariant()
            : null;
    }

    private static string ToTitleCase(string slug)
    {
        var parts = slug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0
            ? "Space"
            : string.Join(' ', parts.Select(static p => char.ToUpperInvariant(p[0]) + p[1..]));
    }
}
