using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal sealed class MeshCallTransport(MeshDirectCallSignalBroker broker) : ICallTransport
{
    public CallTransportKind Kind => CallTransportKind.MeshDirect;

    public bool IsConfigured => true;

    public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
    {
        var serverUrl = broker.TryResolveMeshAdvertisedSfuUrl()
            ?? $"/mesh/v1/calls/{Uri.EscapeDataString(roomId.Value)}/signal";
        return Task.FromResult(new RoomJoinToken(
            ServerUrl: serverUrl,
            Token: string.Empty,
            RoomName: roomId.Value,
            ParticipantIdentity: participant.Id.Value));
    }

    public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        => Task.FromResult(new AgentDispatchResult(Dispatched: true));
}
