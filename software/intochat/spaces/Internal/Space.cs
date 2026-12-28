using IntoChat.Software.Spaces.Contracts;
using IntoChat.Sdk.Orleans;
using System.Text;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Spaces.Internal;

[GenerateSerializer, Alias("intochat.spaces.space-state")]
internal sealed record SpaceState
{
    [Id(0)] public string Title { get; init; } = string.Empty;
    [Id(1)] public string Icon { get; init; } = string.Empty;
    [Id(2)] public SpaceChannelDto[] Channels { get; init; } = [];
    [Id(3)] public SpaceMemberDto[] Members { get; init; } = [];
    [Id(4)] public int ChannelSequence { get; init; }
    [Id(5)] public int SkillSequence { get; init; }
    [Id(6)] public bool RoomSafeAiConsented { get; init; }
    [Id(7)] public ulong MlsEpoch { get; init; }
    [Id(8)] public string? MlsGroupId { get; init; }

    public SpaceSnapshotDto ToSnapshot(string spaceId)
        => new(spaceId, Title, Icon, Channels, Members)
        {
            RoomSafeAiConsented = RoomSafeAiConsented,
            MlsEpoch = MlsEpoch,
        };
}

[GrainType(ISpace.TypeName)]
internal sealed class Space(
    [PersistentState("spaces-space", "brain-state")] IPersistentState<SpaceState> state,
    SpaceInviteSigner signer,
    TimeProvider clock,
    IFastCdcInformationStore? casStore = null,
    IMlsGroupService? mls = null) : Neuron<SpaceState>(state), ISpace
{
    protected override async Task Save(SpaceState next, IReadOnlyList<Signal> signals)
    {
        await base.Save(next, signals);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            for (var i = 0; i < signals.Count; i++)
            {
                await sink.PublishAsync(Id, signals[i], ephemeral: false);
            }
        }
    }

    public Task<SpaceSnapshotDto> GetSnapshotAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.ToSnapshot(Id.Key));
    }

    public async Task<SpaceSnapshotDto> InitializeAsync(string title, string icon, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var ownerId = ResolveCaller()?.For?.Account ?? Id.Brain.Value;
        var now = clock.GetUtcNow();
        var general = new SpaceChannelDto("general", "#general", SpaceChannelKind.TextThread, "Primary space channel");
        var owner = new SpaceMemberDto(ownerId, ownerId, SpaceRole.Owner, now);

        var next = State with
        {
            Title = title.Trim(),
            Icon = icon ?? string.Empty,
            Channels = [general],
            Members = [owner],
            ChannelSequence = 1,
        };

        await Save(next, new SpaceChanged(Id.Key, "initialized"));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<SpaceChannelDto> CreateChannelAsync(
        string name,
        SpaceChannelKind kind,
        string? topic = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var callerId = ResolveCaller()?.For?.Account ?? Id.Brain.Value;
        var member = State.Members.FirstOrDefault(m => string.Equals(m.MemberId, callerId, StringComparison.OrdinalIgnoreCase));
        if (member is null || member.Role < SpaceRole.Admin)
        {
            throw new UnauthorizedAccessException($"Caller '{callerId}' does not have Admin or Owner role to create channels.");
        }

        var nextSeq = State.ChannelSequence + 1;
        var channel = new SpaceChannelDto($"ch-{nextSeq:D4}", name.Trim(), kind, topic);
        var next = State with
        {
            Channels = [.. State.Channels, channel],
            ChannelSequence = nextSeq,
        };

        await Save(next, new SpaceChanged(Id.Key, "channel-created"));
        return channel;
    }

    public Task<SignedSpaceInvite> CreateInviteAsync(
        SpaceRole role,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Invite TTL must be positive.");
        }

        var callerId = ResolveCaller()?.For?.Account ?? Id.Brain.Value;
        var member = State.Members.FirstOrDefault(m => string.Equals(m.MemberId, callerId, StringComparison.OrdinalIgnoreCase));
        if (member is null || member.Role < SpaceRole.Admin)
        {
            throw new UnauthorizedAccessException($"Caller '{callerId}' does not have Admin or Owner role to issue invites.");
        }

        if (role > member.Role)
        {
            throw new UnauthorizedAccessException("Cannot issue an invite with a higher role than the issuer.");
        }

        var invite = signer.Sign(Id.Key, role, clock.GetUtcNow().Add(ttl));
        return Task.FromResult(invite);
    }

    public async Task<SpaceSnapshotDto> JoinWithSignedInviteAsync(
        SignedSpaceInvite invite,
        string displayName,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(invite);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        var now = clock.GetUtcNow();
        if (!signer.Verify(invite, Id.Key, now))
        {
            throw new UnauthorizedAccessException("Space invite token is invalid, tampered, or expired.");
        }

        var memberId = ResolveCaller()?.For?.Account ?? displayName.Trim().ToLowerInvariant();
        var existing = State.Members.FirstOrDefault(m => string.Equals(m.MemberId, memberId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && invite.Role > existing.Role)
        {
            throw new UnauthorizedAccessException("Existing members cannot self-escalate role via invite.");
        }

        var member = new SpaceMemberDto(memberId, displayName.Trim(), invite.Role, now);
        var nextMembers = State.Members
            .Where(m => !string.Equals(m.MemberId, memberId, StringComparison.OrdinalIgnoreCase))
            .Append(member)
            .ToArray();

        var next = State with { Members = nextMembers };
        await Save(next, new SpaceChanged(Id.Key, "member-joined"));
        return next.ToSnapshot(Id.Key);
    }

    public async Task<CrystallizedSkillDto> CrystallizeChannelSkillAsync(
        string channelId,
        string title,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var channel = State.Channels.FirstOrDefault(c =>
            string.Equals(c.ChannelId, channelId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Name, channelId, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Channel '{channelId}' was not found in space '{Id.Key}'.");

        var store = casStore ?? Services.GetService<IFastCdcInformationStore>()
            ?? throw new InvalidOperationException("IFastCdcInformationStore is not registered.");

        var now = clock.GetUtcNow();
        var transcript = $"# {title.Trim()}\nSpace: {State.Title}\nChannel: {channel.Name}\nCrystallizedAtUtc: {now:O}\n";
        var putResult = await store.PutAsync(Encoding.UTF8.GetBytes(transcript), "text/markdown", ct);

        var nextSkillSeq = State.SkillSequence + 1;
        await Save(State with { SkillSequence = nextSkillSeq }, new SpaceChanged(Id.Key, "skill-crystallized"));

        return new CrystallizedSkillDto(
            SkillId: $"skill-{nextSkillSeq:D4}",
            ChannelId: channel.ChannelId,
            Title: title.Trim(),
            ShardCid: putResult.Manifest.RootCid,
            CrystallizedAtUtc: now);
    }

    public async Task<SpaceSnapshotDto> SetRoomSafeAiConsentAsync(
        bool consented,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var callerId = ResolveCaller()?.For?.Account ?? Id.Brain.Value;
        if (State.Members.Length > 0)
        {
            var member = State.Members.FirstOrDefault(m => string.Equals(m.MemberId, callerId, StringComparison.OrdinalIgnoreCase));
            if (member is null || member.Role < SpaceRole.Admin)
            {
                throw new UnauthorizedAccessException($"Caller '{callerId}' does not have Admin or Owner role to change Room-Safe AI consent.");
            }
        }

        const string aiLeafIdentity = "ai-leaf:ino";
        var groupId = State.MlsGroupId ?? $"space:{Id.Key}";
        var nextEpoch = State.MlsEpoch;

        if (mls is not null)
        {
            if (string.IsNullOrWhiteSpace(State.MlsGroupId))
            {
                _ = mls.EnsureGroup(callerId, groupId);
            }

            if (consented && !State.RoomSafeAiConsented)
            {
                var aiKeyPackage = mls.CreateKeyPackage(aiLeafIdentity);
                var outcome = mls.AddMember(callerId, groupId, aiKeyPackage);
                nextEpoch = (ulong)Math.Max(1L, outcome.NewEpoch);
            }
            else if (!consented && State.RoomSafeAiConsented)
            {
                _ = mls.RemoveMember(callerId, groupId, aiLeafIdentity, out var newEpoch);
                nextEpoch = (ulong)Math.Max(1L, newEpoch);
            }
        }
        else if (consented != State.RoomSafeAiConsented)
        {
            nextEpoch = State.MlsEpoch + 1;
        }

        var next = State with
        {
            RoomSafeAiConsented = consented,
            MlsEpoch = nextEpoch,
            MlsGroupId = groupId,
        };

        await Save(next, new SpaceChanged(Id.Key, consented ? "room-safe-ai-enabled" : "room-safe-ai-revoked"));
        return next.ToSnapshot(Id.Key);
    }

    private Caller? ResolveCaller()
    {
        if (this.CurrentCaller() is { } ambient)
        {
            return ambient;
        }

        if (RequestContext.Get("db.test.caller") is string encoded)
        {
            var parts = encoded.Split(':', 3);
            if (parts.Length == 3 && string.Equals(parts[0], "person", StringComparison.Ordinal))
            {
                return Caller.OfPerson(new BrainId(parts[1]), parts[2]);
            }
        }

        return null;
    }
}
