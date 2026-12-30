// Consolidated by IntoChat OS v1.6 Slice 10.

// Source: Contracts/CallContracts.cs
namespace IntoChat.Software.Calls.Contracts
{
    using Orleans;

    public enum CallMediaKind { Audio = 0, Video = 1 }

    [GenerateSerializer, Immutable]
    public sealed record CallRoomParticipant(
        [property: Id(0)] string Id,
        [property: Id(1)] string DisplayName,
        [property: Id(2)] bool IsHuman);

    [GenerateSerializer, Immutable]
    public sealed record CallRoomInvite(
        [property: Id(0)] string Code,
        [property: Id(1)] DateTimeOffset ExpiresAtUtc);

    [GenerateSerializer, Immutable]
    public sealed record CallRoomSnapshot(
        [property: Id(0)] string RoomId,
        [property: Id(1)] string ConversationId,
        [property: Id(2)] bool IncludeIno,
        [property: Id(3)] CallMediaKind Media,
        [property: Id(4)] bool AgentDispatched,
        [property: Id(5)] string? AgentDispatchError,
        [property: Id(6)] CallRoomParticipant[] Participants,
        [property: Id(7)] CallRoomInvite[] Invites,
        [property: Id(8)] string? HostBrain = null,
        [property: Id(9)] CallRoomParticipant[]? Attendees = null)
    {
        public int HumanCount => Participants.Count(static p => p.IsHuman);
    }

    [GenerateSerializer, Immutable]
    public sealed record CallRoomJoinResult(
        [property: Id(0)] CallRoomSnapshot Snapshot,
        [property: Id(1)] bool WasEmpty);

    [GenerateSerializer, Immutable]
    public sealed record CallTranscriptLine(
        [property: Id(0)] string TurnId,
        [property: Id(1)] string SpeakerId,
        [property: Id(2)] string Speaker,
        [property: Id(3)] string Text,
        [property: Id(4)] DateTimeOffset At,
        [property: Id(5)] bool IsFinal = true);

    [GenerateSerializer]
    public sealed record CallRoomStateChanged(
        [property: Id(0)] string RoomId,
        [property: Id(1)] string ConversationId,
        [property: Id(2)] bool Active,
        [property: Id(3)] bool VideoEnabled,
        [property: Id(4)] string? InitiatorName = null) : Signal;
}

// Source: Contracts/CallSignals.cs
namespace IntoChat.Software.Calls.Contracts
{
    using Orleans;

    [GenerateSerializer]
    public sealed record CallStarted(
        [property: Id(0)] string CallId,
        [property: Id(1)] string ConversationId,
        [property: Id(2)] string TransportKind) : Signal;

    [GenerateSerializer]
    public sealed record SpeechTranscribed(
        [property: Id(0)] string CallId,
        [property: Id(1)] string SpeakerId,
        [property: Id(2)] string SpeakerName,
        [property: Id(3)] string Text,
        [property: Id(4)] DateTimeOffset At) : Signal;

    [GenerateSerializer]
    public sealed record CallEnded(
        [property: Id(0)] string CallId,
        [property: Id(1)] string ConversationId,
        [property: Id(2)] TimeSpan Duration,
        [property: Id(3)] int TranscriptLineCount) : Signal;
}

// Source: Contracts/ICallArchive.cs
namespace IntoChat.Software.Calls.Contracts
{
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Contracts;
    using IntoChat.Sdk.Connectors.Connections;
    using IntoChat.Sdk.Tools;
    using Orleans;

    [GenerateSerializer]
    public sealed record CallRecordParticipantDto(
        [property: Id(0)] string BrainId,
        [property: Id(1)] string? Account,
        [property: Id(2)] string DisplayName,
        [property: Id(3)] string Role)
    {
        public const string RoleHost = "host";
        public const string RoleParticipant = "participant";
        public const string RoleGuest = "guest";
        public bool IsRegistered => !string.IsNullOrWhiteSpace(BrainId);
    }

    [GenerateSerializer]
    public sealed record CallRecordDto(
        [property: Id(0)] string CallId,
        [property: Id(1)] string HostBrain,
        [property: Id(2)] string ConversationId,
        [property: Id(3)] DateTimeOffset StartedAt,
        [property: Id(4)] DateTimeOffset EndedAt,
        [property: Id(5)] string Media,
        [property: Id(6)] CallRecordParticipantDto[] Participants,
        [property: Id(7)] CallTranscriptLine[] Transcript,
        [property: Id(8)] string? Summary,
        [property: Id(9)] string? SummaryProse = null,
        [property: Id(10)] string[]? KeyDecisions = null,
        [property: Id(11)] string[]? ActionItems = null,
        [property: Id(12)] string[]? ToolsUsed = null);

    [GenerateSerializer]
    public sealed record CallShareDto(
        [property: Id(0)] string ShareId,
        [property: Id(1)] string CallId,
        [property: Id(2)] string HostBrain,
        [property: Id(3)] string ToBrain,
        [property: Id(4)] string ToAccount,
        [property: Id(5)] DateTimeOffset CreatedAt);

    [GenerateSerializer]
    public sealed record CallArchiveItem(
        [property: Id(0)] string CallId,
        [property: Id(1)] string HostBrain,
        [property: Id(2)] string ConversationId,
        [property: Id(3)] DateTimeOffset StartedAt,
        [property: Id(4)] DateTimeOffset EndedAt,
        [property: Id(5)] string Media,
        [property: Id(6)] string[] Participants,
        [property: Id(7)] int LineCount,
        [property: Id(8)] string? Summary);

    [NeuronAlias(ICallArchive.Type), DefaultNeuronType(ICallArchive.Type), DefaultNeuronKey(DefaultKey), Shareable]
    public interface ICallArchive : Orleans.IGrainWithStringKey
    {
        const string Type = "ai.call-archive";
        const string DefaultKey = "default";
        const int MaxRecords = 200;
        const int MaxShares = 1_000;

        static NeuronId IdOf(BrainId brain) => new(brain, Type, DefaultKey);

        [Shared] Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default);
        [Shared] Task ImportAsync(CallRecordDto record, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default);
        [Shared] Task MarkDeliveredAsync(string shareId, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default);
    }
}

// Source: Contracts/ICallRoom.cs
namespace IntoChat.Software.Calls.Contracts
{
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Contracts;
    using IntoChat.Sdk.Connectors.Connections;
    using IntoChat.Sdk.Tools;

    [NeuronAlias(ICallRoom.Type), DefaultNeuronType(ICallRoom.Type), Shareable]
    public interface ICallRoom : Orleans.IGrainWithStringKey
    {
        const string Type = "ai.call-room";
        static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId);

        [Shared, Orleans.Concurrency.ReadOnly] Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default);
        [Shared] Task<CallRoomSnapshot> ConfigureAsync(string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default);
        [Shared]
        Task<CallRoomJoinResult> JoinAsync(
            string conversationId, string participantId, string displayName, bool isHuman,
            bool? includeIno = null, string? inviteCode = null, CancellationToken ct = default);
        [Shared] Task LeaveAsync(string participantId, CancellationToken ct = default);
        [Shared] Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default);
        Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default);
        [Shared] Task<CallRoomInvite> IssueInviteAsync(string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default);
        [Shared, Orleans.Concurrency.ReadOnly] Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default);
    }
}

// Source: Contracts/ICallTranscript.cs
namespace IntoChat.Software.Calls.Contracts
{
    using IntoChat.Contracts;
    using IntoChat.Sdk.Connectors.Connections;
    using IntoChat.Sdk.Tools;

    [NeuronAlias(ICallTranscript.Type), DefaultNeuronType(ICallTranscript.Type), DefaultNeuronKey(DefaultKey)]
    public interface ICallTranscript : Orleans.IGrainWithStringKey
    {
        const string Type = "ai.call-transcript";
        const string DefaultKey = "default";
        const int MaxLines = 2_000;

        const string AssistantSpeakerId = "assistant";

        static NeuronId IdOf(BrainId hostBrain, string roomId) => new(hostBrain, Type, roomId.Trim());

        Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default);

        [Orleans.Concurrency.ReadOnly]
        Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default);
    }
}


namespace IntoChat.Software.Calls.Contracts
{
    using IntoChat.Contracts;
    using IntoChat.Sdk.UI.Screens;

    [NeuronAlias("app.calls"), DefaultNeuronType("app.calls")]
    public interface ICallsScreen : IScreen;
}
