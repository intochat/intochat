using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Friends;

public sealed record HuddleParticipant(
    string Handle,
    string DisplayName,
    bool IsAgent,
    bool IsMuted,
    bool IsSpeaking);

public sealed record HuddleRoomState(
    string RoomId,
    bool Active,
    bool WakeWordOnlyForIno,
    HuddleParticipant[] Participants);

/// <summary>
/// Multi-party Voice Huddle room contract (You + Friend(s) + Ino).
/// In multi-human huddles, Ino listens passively and speaks only on wake phrase ("Hey Ino")
/// or explicit Push-to-Ask.
/// </summary>
[NeuronAlias("huddle.room"), DefaultNeuronType("huddle.room")]
public interface IHuddleRoom
{
    static string Key(string brainId, string roomId) => $"{brainId}/{roomId}";

    [ReadOnlyCall, Interleaves]
    Task<HuddleRoomState> Read(CancellationToken ct = default);

    Task<HuddleRoomState> Join(string handle, string displayName, CancellationToken ct = default);

    Task<HuddleRoomState> Leave(string handle, CancellationToken ct = default);

    Task<HuddleRoomState> SetMuted(string handle, bool muted, CancellationToken ct = default);

    Task PushToAskIno(string handle, string? promptHint = null, CancellationToken ct = default);
}
