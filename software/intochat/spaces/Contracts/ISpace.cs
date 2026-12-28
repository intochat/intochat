using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Spaces.Contracts;

public enum SpaceChannelKind
{
    TextThread = 0,
    BroadcastFeed = 1,
    VoiceStage = 2,
    CanvasPin = 3,
}

public enum SpaceRole
{
    Guest = 0,
    Member = 1,
    Moderator = 2,
    Admin = 3,
    Owner = 4,
}

[GenerateSerializer, Immutable, Alias("spaces.channel")]
public sealed record SpaceChannelDto(
    [property: Id(0)] string ChannelId,
    [property: Id(1)] string Name,
    [property: Id(2)] SpaceChannelKind Kind,
    [property: Id(3)] string? Topic = null);

[GenerateSerializer, Immutable, Alias("spaces.member")]
public sealed record SpaceMemberDto(
    [property: Id(0)] string MemberId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] SpaceRole Role,
    [property: Id(3)] DateTimeOffset JoinedAtUtc);

[GenerateSerializer, Immutable, Alias("spaces.signed-invite")]
public sealed record SignedSpaceInvite(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] SpaceRole Role,
    [property: Id(2)] DateTimeOffset ExpiresAtUtc,
    [property: Id(3)] string Nonce,
    [property: Id(4)] string SignatureHex);

[GenerateSerializer, Immutable, Alias("spaces.crystallized-skill")]
public sealed record CrystallizedSkillDto(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string ChannelId,
    [property: Id(2)] string Title,
    [property: Id(3)] ShardCid ShardCid,
    [property: Id(4)] DateTimeOffset CrystallizedAtUtc);

[GenerateSerializer, Immutable, Alias("spaces.snapshot")]
public sealed record SpaceSnapshotDto(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Icon,
    [property: Id(3)] SpaceChannelDto[] Channels,
    [property: Id(4)] SpaceMemberDto[] Members)
{
    [Id(5)] public bool RoomSafeAiConsented { get; init; }
    [Id(6)] public ulong MlsEpoch { get; init; }
}

[GenerateSerializer, Signal("spaces.changed")]
public sealed record SpaceChanged(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Action) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ISpace : INeuron
{
    const string TypeName = "spaces.space";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<SpaceSnapshotDto> GetSnapshotAsync(CancellationToken ct = default);

    Task<SpaceSnapshotDto> InitializeAsync(string title, string icon, CancellationToken ct = default);

    Task<SpaceChannelDto> CreateChannelAsync(
        string name,
        SpaceChannelKind kind,
        string? topic = null,
        CancellationToken ct = default);

    Task<SignedSpaceInvite> CreateInviteAsync(
        SpaceRole role,
        TimeSpan ttl,
        CancellationToken ct = default);

    Task<SpaceSnapshotDto> JoinWithSignedInviteAsync(
        SignedSpaceInvite invite,
        string displayName,
        CancellationToken ct = default);

    Task<CrystallizedSkillDto> CrystallizeChannelSkillAsync(
        string channelId,
        string title,
        CancellationToken ct = default);

    Task<SpaceSnapshotDto> SetRoomSafeAiConsentAsync(
        bool consented,
        CancellationToken ct = default);
}

[NeuronAlias("app.spaces"), DefaultNeuronType("app.spaces")]
public interface ISpacesScreen : IScreen;
