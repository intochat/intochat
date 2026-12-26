using System.Security.Cryptography;
using System.Text;
using IntoChat.Chat.Contracts;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Chat.Spaces;

[GenerateSerializer, Alias("chat.space-state")]
internal sealed record SpaceState
{
    [Id(0)] public bool Initialized { get; init; }
    [Id(1)] public string Title { get; init; } = "Space";
    [Id(2)] public string Icon { get; init; } = "sparkles";
    [Id(3)] public string AccentHex { get; init; } = "#1F5EFF";
    [Id(4)] public long Revision { get; init; }
    [Id(5)] public SpaceCategoryDto[] Categories { get; init; } = [];
    [Id(6)] public SpaceChannelDto[] Channels { get; init; } = [];
    [Id(7)] public SpaceMemberDto[] Members { get; init; } = [];
    [Id(8)] public string? DefaultChannelId { get; init; }
}

[GrainType(ISpace.TypeName)]
internal sealed class Space(
    [PersistentState("space", "brain-state")] IPersistentState<SpaceState> state)
    : Neuron<SpaceState>(state), ISpace
{
    private const string DefaultCategoryId = "cat-general";

    static Space()
    {
        RuntimeProtocol.Register(ChatContractsJsonContext.Default);
    }

    protected override async Task Save(SpaceState next, IReadOnlyList<Signal> signals)
    {
        await base.Save(next, signals);
        if (GrainContext is null && Services.GetService<IGrainSignalSink>() is { } sink)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await sink.PublishAsync(Id, signals[i], ephemeral: false);
            }
        }
    }

    public Task<SpaceSnapshotDto> GetSnapshot(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(BuildSnapshot(State));
    }

    public async Task<SpaceSnapshotDto> Initialize(
        string title,
        string ownerAccount,
        string? icon = null,
        string? accentHex = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerAccount);
        ct.ThrowIfCancellationRequested();

        if (State.Initialized)
        {
            return BuildSnapshot(State);
        }

        var generalId = "ch-general";
        var feedId = "ch-feed";
        var next = new SpaceState
        {
            Initialized = true,
            Title = title.Trim(),
            Icon = string.IsNullOrWhiteSpace(icon) ? "sparkles" : icon.Trim(),
            AccentHex = string.IsNullOrWhiteSpace(accentHex) ? "#1F5EFF" : accentHex.Trim(),
            Revision = 1,
            DefaultChannelId = generalId,
            Categories = [new SpaceCategoryDto(DefaultCategoryId, "General", Order: 0)],
            Channels =
            [
                new SpaceChannelDto(generalId, DefaultCategoryId, "general", Kind: 0, BackingNeuronKey: $"conversations/space-{Id.Key}-{generalId}", Order: 0),
                new SpaceChannelDto(feedId, DefaultCategoryId, "feed", Kind: 1, BackingNeuronKey: $"social.posts/space-{Id.Key}-{feedId}", Order: 1),
            ],
            Members =
            [
                new SpaceMemberDto(ownerAccount.Trim(), ownerAccount.Trim(), Role: 4, IsAgent: false),
            ],
        };

        await Save(next, new SpaceChangedSignal(Id.Key, next.Revision, "initialized"));
        return BuildSnapshot(next);
    }

    public async Task<SpaceChannelDto> CreateChannel(
        string name,
        int kind,
        string? categoryId = null,
        string? topic = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ct.ThrowIfCancellationRequested();

        var cleanName = name.Trim();
        var clampedKind = Math.Clamp(kind, 0, 4);
        var catId = string.IsNullOrWhiteSpace(categoryId) ? DefaultCategoryId : categoryId.Trim();
        var channelId = $"ch-{Guid.NewGuid():N}"[..11];
        var backingPrefix = clampedKind == 1 ? "social.posts" : "conversations";
        var channel = new SpaceChannelDto(
            ChannelId: channelId,
            CategoryId: catId,
            Name: cleanName,
            Kind: clampedKind,
            BackingNeuronKey: $"{backingPrefix}/space-{Id.Key}-{channelId}",
            Order: State.Channels.Length,
            Topic: string.IsNullOrWhiteSpace(topic) ? null : topic.Trim());

        var categories = State.Categories.Any(c => string.Equals(c.CategoryId, catId, StringComparison.Ordinal))
            ? State.Categories
            : [.. State.Categories, new SpaceCategoryDto(catId, catId, State.Categories.Length)];

        var next = State with
        {
            Initialized = true,
            Revision = State.Revision + 1,
            Categories = categories,
            Channels = [.. State.Channels, channel],
            DefaultChannelId = State.DefaultChannelId ?? channelId,
        };

        await Save(next, new SpaceChangedSignal(Id.Key, next.Revision, "channel-created"));
        return channel;
    }

    public Task<string> CreateInviteUri(int role, string? label = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var clampedRole = Math.Clamp(role, 0, 4);
        var encodedBrain = Uri.EscapeDataString(Id.Brain.Value);
        var encodedSpace = Uri.EscapeDataString(Id.Key);
        var uri = $"intochat://space/{encodedBrain}/{encodedSpace}?role={clampedRole}";
        return Task.FromResult(uri);
    }

    public async Task<SpaceSnapshotDto> JoinMember(
        string account,
        string displayName,
        int role,
        bool isAgent = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ct.ThrowIfCancellationRequested();

        var cleanAccount = account.Trim();
        var cleanDisplay = string.IsNullOrWhiteSpace(displayName) ? cleanAccount : displayName.Trim();
        var member = new SpaceMemberDto(cleanAccount, cleanDisplay, Math.Clamp(role, 0, 4), isAgent);
        var members = State.Members
            .Where(m => !string.Equals(m.Account, cleanAccount, StringComparison.OrdinalIgnoreCase))
            .Append(member)
            .ToArray();

        var next = State with
        {
            Initialized = true,
            Revision = State.Revision + 1,
            Members = members,
        };

        await Save(next, new SpaceChangedSignal(Id.Key, next.Revision, "member-joined"));
        return BuildSnapshot(next);
    }

    public Task<CrystallizedThreadSkillDto> CrystallizeThreadSkill(
        string channelId,
        string title,
        string? summary = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var cleanChannel = channelId.Trim();
        var cleanTitle = title.Trim();
        var cleanSummary = string.IsNullOrWhiteSpace(summary)
            ? $"Crystallized from {cleanChannel} at {Clock.GetUtcNow():O}"
            : summary.Trim();
        var payload = $"{Id.Key}|{cleanChannel}|{cleanTitle}|{cleanSummary}";
        var bytes = Encoding.UTF8.GetBytes(payload);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var skillId = $"skill-{sha[..12]}";

        return Task.FromResult(new CrystallizedThreadSkillDto(
            SkillId: skillId,
            Title: cleanTitle,
            Summary: cleanSummary,
            SourceThreadId: cleanChannel,
            CasSha256: sha,
            SizeBytes: bytes.LongLength));
    }

    private SpaceSnapshotDto BuildSnapshot(SpaceState s) => new(
        SpaceId: Id.Key,
        Title: s.Title,
        Icon: s.Icon,
        AccentHex: s.AccentHex,
        HostBrainId: Id.Brain.Value,
        Revision: s.Revision,
        Categories: s.Categories,
        Channels: s.Channels,
        Members: s.Members,
        DefaultChannelId: s.DefaultChannelId);
}
