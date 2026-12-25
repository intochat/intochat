using System.ComponentModel;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Chat.Contracts;

[Signal("spaces.changed")]
[GenerateSerializer, Immutable, Alias("chat.spaces.changed")]
public sealed record SpaceChangedSignal(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] long Revision,
    [property: Id(2)] string Reason) : Signal;

[GenerateSerializer, Immutable, Alias("chat.spaces.category")]
public sealed record SpaceCategoryDto(
    [property: Id(0)] string CategoryId,
    [property: Id(1)] string Title,
    [property: Id(2)] int Order = 0,
    [property: Id(3)] bool Collapsed = false);

[GenerateSerializer, Immutable, Alias("chat.spaces.channel")]
public sealed record SpaceChannelDto(
    [property: Id(0)] string ChannelId,
    [property: Id(1)] string CategoryId,
    [property: Id(2)] string Name,
    [property: Id(3)] int Kind,
    [property: Id(4)] string BackingNeuronKey,
    [property: Id(5)] int Order = 0,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Topic = null,
    [property: Id(7)] int UnreadCount = 0,
    [property: Id(8)] int ActiveVoiceCount = 0,
    [property: Id(9)] bool IsScreenSharing = false);

[GenerateSerializer, Immutable, Alias("chat.spaces.member")]
public sealed record SpaceMemberDto(
    [property: Id(0)] string Account,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] int Role,
    [property: Id(3)] bool IsAgent = false,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarUrl = null);

[GenerateSerializer, Immutable, Alias("chat.spaces.summary")]
public sealed record SpaceSummaryDto(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Icon = "sparkles",
    [property: Id(3)] string AccentHex = "#1F5EFF",
    [property: Id(4)] string HostBrainId = "",
    [property: Id(5)] int MemberCount = 1,
    [property: Id(6)] int UnreadCount = 0,
    [property: Id(7)] int MentionCount = 0,
    [property: Id(8)] bool HasActiveVoice = false);

[GenerateSerializer, Immutable, Alias("chat.spaces.snapshot")]
public sealed record SpaceSnapshotDto(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Icon = "sparkles",
    [property: Id(3)] string AccentHex = "#1F5EFF",
    [property: Id(4)] string HostBrainId = "",
    [property: Id(5)] long Revision = 0,
    [property: Id(6)] SpaceCategoryDto[]? Categories = null,
    [property: Id(7)] SpaceChannelDto[]? Channels = null,
    [property: Id(8)] SpaceMemberDto[]? Members = null,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultChannelId = null);

[GenerateSerializer, Immutable, Alias("chat.spaces.crystallized-skill")]
public sealed record CrystallizedThreadSkillDto(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string SourceThreadId,
    [property: Id(4)] string CasSha256,
    [property: Id(5)] long SizeBytes = 0);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain directory of spaces, creation, and invite joining.")]
public interface ISpacesDirectory : IGrainWithStringKey
{
    const string TypeName = "spaces.directory";
    const string DefaultKey = "default";

    [Orleans.Concurrency.ReadOnly]
    Task<SpaceSummaryDto[]> ListSpaces(CancellationToken ct = default);

    Task<SpaceSnapshotDto> CreateSpace(
        string title,
        string? description = null,
        string? icon = null,
        string? accentHex = null,
        CancellationToken ct = default);

    Task<SpaceSnapshotDto> JoinByInvite(
        string inviteUri,
        string? displayName = null,
        CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
[Description("Space aggregate managing categories, channels, members, invites, and thread skill crystallization.")]
public interface ISpace : IGrainWithStringKey
{
    const string TypeName = "spaces";

    [Orleans.Concurrency.ReadOnly]
    Task<SpaceSnapshotDto> GetSnapshot(CancellationToken ct = default);

    Task<SpaceSnapshotDto> Initialize(
        string title,
        string ownerAccount,
        string? icon = null,
        string? accentHex = null,
        CancellationToken ct = default);

    Task<SpaceChannelDto> CreateChannel(
        string name,
        int kind,
        string? categoryId = null,
        string? topic = null,
        CancellationToken ct = default);

    Task<string> CreateInviteUri(
        int role,
        string? label = null,
        CancellationToken ct = default);

    Task<SpaceSnapshotDto> JoinMember(
        string account,
        string displayName,
        int role,
        bool isAgent = false,
        CancellationToken ct = default);

    Task<CrystallizedThreadSkillDto> CrystallizeThreadSkill(
        string channelId,
        string title,
        string? summary = null,
        CancellationToken ct = default);
}
