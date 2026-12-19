using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps.Spaces;

internal static partial class SpaceAggregate
{
    public static SpaceState Configure(SpaceState state, string title, string? icon, string? accentHex)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var cleanTitle = title.Trim();
        if (cleanTitle.Length > 80)
        {
            throw new ArgumentOutOfRangeException(nameof(title), "Space title cannot exceed 80 characters.");
        }

        return state with
        {
            Title = cleanTitle,
            Icon = string.IsNullOrWhiteSpace(icon) ? state.Icon : icon.Trim(),
            AccentHex = NormalizeHex(accentHex) ?? state.AccentHex,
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
        var category = existingIdx >= 0
            ? list[existingIdx] with { Title = cleanTitle, Order = order ?? list[existingIdx].Order }
            : new SpaceCategoryDto(resolvedId, cleanTitle, order ?? (list.Count == 0 ? 0 : list.Max(static c => c.Order) + 1));

        if (existingIdx >= 0) { list[existingIdx] = category; }
        else { list.Add(category); }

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
        var targetCategory = ResolveTargetCategory(state, categoryId, kind);
        var uniqueId = AllocateUniqueChannelId(state.Channels, slug);
        var backingKey = BuildBackingNeuronKey(state.SpaceId, uniqueId, kind);
        var inCat = state.Channels.Where(c => string.Equals(c.CategoryId, targetCategory, StringComparison.Ordinal)).ToArray();
        var nextOrder = inCat.Length == 0 ? 0 : inCat.Max(static c => c.Order) + 1;
        var created = new SpaceChannelDto(uniqueId, targetCategory, displayName, kind, backingKey, nextOrder, Topic: string.IsNullOrWhiteSpace(topic) ? null : topic.Trim());

        return (state with
        {
            Channels = [.. state.Channels, created],
            DefaultChannelId = state.DefaultChannelId ?? created.ChannelId,
            Revision = state.Revision + 1,
        }, created);
    }

    public static SpaceState DeleteChannel(SpaceState state, string channelId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        var clean = channelId.Trim();
        var remaining = state.Channels.Where(c => !string.Equals(c.ChannelId, clean, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (remaining.Length == state.Channels.Length) { throw new KeyNotFoundException($"Channel '{clean}' does not exist in Space '{state.SpaceId}'."); }
        if (remaining.Length == 0) { throw new InvalidOperationException("A Space must retain at least one channel."); }

        var nextDefault = string.Equals(state.DefaultChannelId, clean, StringComparison.OrdinalIgnoreCase) ? remaining[0].ChannelId : state.DefaultChannelId;
        return state with { Channels = remaining, DefaultChannelId = nextDefault, Revision = state.Revision + 1 };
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
        if (role > actorRole) { throw new UnauthorizedAccessException($"Cannot grant role '{role}' higher than caller's role '{actorRole}'."); }

        var cleanAcc = new AccountId(account.Value.Trim());
        var cleanName = string.IsNullOrWhiteSpace(displayName) ? cleanAcc.Value : displayName.Trim();
        var list = state.Members.ToList();
        var idx = list.FindIndex(m => string.Equals(m.Account.Value, cleanAcc.Value, StringComparison.OrdinalIgnoreCase));
        var member = BuildOrUpdateMember(list, idx, cleanAcc, cleanName, role, isAgent, actorRole, now);
        if (idx >= 0) { list[idx] = member; }
        else { list.Add(member); }

        var ordered = list.OrderByDescending(static m => (int)m.Role).ThenBy(static m => m.IsAgent).ThenBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
        return (state with { Members = ordered, Revision = state.Revision + 1 }, member);
    }

    public static SpaceState RemoveMember(SpaceState state, AccountId account, SpaceRole actorRole)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var clean = account.Value.Trim();
        var target = state.Members.FirstOrDefault(m => string.Equals(m.Account.Value, clean, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Member '{clean}' was not found in Space '{state.SpaceId}'.");

        ValidateMemberRemoval(state, target, actorRole);
        var remaining = state.Members.Where(m => !string.Equals(m.Account.Value, clean, StringComparison.OrdinalIgnoreCase)).ToArray();
        return state with { Members = remaining, Revision = state.Revision + 1 };
    }

    private static string ResolveTargetCategory(SpaceState state, string? categoryId, SpaceChannelKind kind)
    {
        if (!string.IsNullOrWhiteSpace(categoryId)
            && state.Categories.FirstOrDefault(c => string.Equals(c.CategoryId, categoryId.Trim(), StringComparison.OrdinalIgnoreCase)) is { } match)
        {
            return match.CategoryId;
        }
        return kind == SpaceChannelKind.VoiceStage && state.Categories.Any(static c => c.CategoryId == VoiceLoungesCategoryId)
            ? VoiceLoungesCategoryId
            : (state.Categories.FirstOrDefault()?.CategoryId ?? GeneralCategoryId);
    }

    private static string AllocateUniqueChannelId(SpaceChannelDto[] channels, string slug)
    {
        var uniqueId = slug;
        var existingIds = channels.Select(static c => c.ChannelId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 2; !existingIds.Add(uniqueId); n++) { uniqueId = $"{slug}-{n}"; }
        return uniqueId;
    }

    private static SpaceMemberDto BuildOrUpdateMember(
        List<SpaceMemberDto> list,
        int idx,
        AccountId account,
        string displayName,
        SpaceRole role,
        bool isAgent,
        SpaceRole actorRole,
        DateTimeOffset now)
    {
        if (idx < 0) { return new SpaceMemberDto(account, displayName, role, now, isAgent); }
        var prev = list[idx];
        if (prev.Role == SpaceRole.Owner && actorRole != SpaceRole.Owner)
        {
            throw new UnauthorizedAccessException("Only a Space Owner may modify another Owner.");
        }
        return prev with { DisplayName = displayName, Role = role, IsAgent = isAgent };
    }

    private static void ValidateMemberRemoval(SpaceState state, SpaceMemberDto target, SpaceRole actorRole)
    {
        if (target.Role == SpaceRole.Owner)
        {
            if (state.Members.Count(static m => m.Role == SpaceRole.Owner && !m.IsAgent) <= 1)
            {
                throw new InvalidOperationException("Cannot remove the last Owner of a Space.");
            }
            if (actorRole != SpaceRole.Owner) { throw new UnauthorizedAccessException("Only an Owner may remove another Owner."); }
        }
        else if (target.Role >= actorRole && actorRole != SpaceRole.Owner)
        {
            throw new UnauthorizedAccessException($"Role '{actorRole}' cannot remove member with role '{target.Role}'.");
        }
    }

    private static string? NormalizeHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith('#')) { trimmed = "#" + trimmed; }
        return trimmed.Length is 7 or 9 && trimmed[1..].All(Uri.IsHexDigit) ? trimmed.ToUpperInvariant() : null;
    }
}
