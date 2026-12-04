using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Flutter.Conversations;

/// <summary>
/// Reference to the active collaborative Split-Stage Canvas pinned inside a conversation or shared room.
/// </summary>
[GenerateSerializer, Alias("chat.active-stage-ref")]
public sealed record ActiveStageRef(
    [property: Id(0)] string StageKind,
    [property: Id(1)] string TargetNeuronUri,
    [property: Id(2)] string? VfsPath,
    [property: Id(3)] string Title,
    [property: Id(4)] string? ActiveActorHandle = null,
    [property: Id(5)] string AccessRole = "Editor");

/// <summary>
/// Ephemeral multiplayer presence signal broadcast when a participant or room-safe agent
/// views or edits the active Split-Stage Canvas.
/// </summary>
[Signal("stage.presence-updated")]
public sealed record StagePresenceUpdated(
    string ConversationKey,
    string ActorHandle,
    double? CursorX = null,
    double? CursorY = null,
    string Status = "viewing") : Signal;

/// <summary>
/// Room-safe collaborative stage pin &amp; presence contract. Enforces room membership / <c>IOffers</c>
/// grants so admitted friends and room-safe agents can co-edit without accessing host private memory.
/// </summary>
[RoomSafe]
[NeuronAlias("chat.shared-stage"), DefaultNeuronType("chat.shared-stage")]
public interface ISharedStage
{
    [ReadOnlyCall, Interleaves]
    Task<ActiveStageRef?> ReadActiveStage(string conversationKey, CancellationToken ct = default);

    [Interleaves]
    Task<ActiveStageRef> PinStage(string conversationKey, ActiveStageRef stage, CancellationToken ct = default);

    [Interleaves]
    Task ClearStage(string conversationKey, CancellationToken ct = default);

    [Interleaves]
    Task UpdatePresence(StagePresenceUpdated presence, CancellationToken ct = default);
}
