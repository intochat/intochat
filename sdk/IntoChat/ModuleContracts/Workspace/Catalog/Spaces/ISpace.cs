using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Components;
using IntoChat.Contracts;
using IntoChat.Capabilities.Identity;

namespace IntoChat.Modules.Apps.Spaces;

[JsonConverter(typeof(JsonStringEnumConverter<SpaceChannelKind>))]
public enum SpaceChannelKind
{
    Text = 0,
    Feed = 1,
    VoiceStage = 2,
    AgentOps = 3,
    MediaVault = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter<SpaceRole>))]
public enum SpaceRole
{
    Guest = 0,
    Member = 1,
    Builder = 2,
    Admin = 3,
    Owner = 4,
}

[JsonConverter(typeof(JsonStringEnumConverter<RichEmbedKind>))]
public enum RichEmbedKind
{
    CodePatch = 0,
    SkillBundle = 1,
    CiRun = 2,
    CasFile = 3,
    PinnedScreen = 4,
    Poll = 5,
}

[GenerateSerializer, Alias("chat.rich-embed")]
public sealed record RichEmbedDto(
    [property: Id(0), JsonConverter(typeof(JsonStringEnumConverter<RichEmbedKind>))] RichEmbedKind Kind,
    [property: Id(1)] string Title,
    [property: Id(2), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetId = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CasSha256 = null,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PayloadJson = null,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LanguageOrMime = null,
    [property: Id(7)] long? SizeBytes = null);

[GenerateSerializer, Alias("spaces.category")]
public sealed record SpaceCategoryDto(
    [property: Id(0)] string CategoryId,
    [property: Id(1)] string Title,
    [property: Id(2)] int Order,
    [property: Id(3)] bool Collapsed = false);

[GenerateSerializer, Alias("spaces.channel")]
public sealed record SpaceChannelDto(
    [property: Id(0)] string ChannelId,
    [property: Id(1)] string CategoryId,
    [property: Id(2)] string Name,
    [property: Id(3), JsonConverter(typeof(JsonStringEnumConverter<SpaceChannelKind>))] SpaceChannelKind Kind,
    [property: Id(4)] string BackingNeuronKey,
    [property: Id(5)] int Order,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Topic = null,
    [property: Id(7)] int UnreadCount = 0,
    [property: Id(8)] int ActiveVoiceCount = 0,
    [property: Id(9)] bool IsScreenSharing = false);

[GenerateSerializer, Alias("spaces.member")]
public sealed record SpaceMemberDto(
    [property: Id(0)] AccountId Account,
    [property: Id(1)] string DisplayName,
    [property: Id(2), JsonConverter(typeof(JsonStringEnumConverter<SpaceRole>))] SpaceRole Role,
    [property: Id(3)] DateTimeOffset JoinedAtUtc,
    [property: Id(4)] bool IsAgent = false,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null);

[GenerateSerializer, Alias("spaces.summary")]
public sealed record SpaceSummaryDto(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Icon,
    [property: Id(3)] string AccentHex,
    [property: Id(4)] string HostBrainId,
    [property: Id(5)] int MemberCount,
    [property: Id(6)] int UnreadCount,
    [property: Id(7)] int MentionCount,
    [property: Id(8)] bool HasActiveVoice);

[GenerateSerializer, Alias("spaces.snapshot")]
public sealed record SpaceSnapshotDto(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Icon,
    [property: Id(3)] string AccentHex,
    [property: Id(4)] string HostBrainId,
    [property: Id(5)] long Revision,
    [property: Id(6)] SpaceCategoryDto[] Categories,
    [property: Id(7)] SpaceChannelDto[] Channels,
    [property: Id(8)] SpaceMemberDto[] Members,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultChannelId = null);

[GenerateSerializer, Alias("spaces.crystallized-skill")]
public sealed record CrystallizedThreadSkillDto(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string SourceThreadId,
    [property: Id(4)] string CasSha256,
    [property: Id(5)] long SizeBytes,
    [property: Id(6)] DateTimeOffset CreatedAtUtc);

[Signal("spaces.changed")]
public sealed record SpaceChanged(string SpaceId, string Action, long Revision) : Signal;

[Shareable, NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Native IntoChat Space uniting #text ConversationNeuron channels, Social PostsNeuron feeds, persistent LiveKit CallRoomNeuron voice/screen lounges, agent-ops streams, and media vaults.")]
public interface ISpace
{
    const string TypeName = "spaces";
    const string DefaultKey = "main";

    [Shared, Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<SpaceSnapshotDto> GetSnapshot(CancellationToken ct = default);

    Task<SpaceSnapshotDto> ConfigureSpace(string title, string? icon = null, string? accentHex = null, CancellationToken ct = default);

    Task<SpaceCategoryDto> UpsertCategory(string title, string? categoryId = null, int? order = null, CancellationToken ct = default);

    Task<SpaceChannelDto> CreateChannel(
        string name,
        SpaceChannelKind kind,
        string? categoryId = null,
        string? topic = null,
        CancellationToken ct = default);

    Task DeleteChannel(string channelId, CancellationToken ct = default);

    Task<SpaceMemberDto> UpsertMember(AccountId account, string displayName, SpaceRole role, bool isAgent = false, CancellationToken ct = default);

    Task RemoveMember(AccountId account, CancellationToken ct = default);

    Task<string> CreateInviteUri(SpaceRole grantedRole = SpaceRole.Member, TimeSpan? ttl = null, CancellationToken ct = default);

    [Shared, Orleans.Concurrency.ReadOnly]
    Task<SpaceSnapshotDto> RedeemInvite(string inviteUri, string? displayName = null, CancellationToken ct = default);

    Task<CrystallizedThreadSkillDto> CrystallizeThreadSkill(string channelId, string title, string? summary = null, CancellationToken ct = default);
}
