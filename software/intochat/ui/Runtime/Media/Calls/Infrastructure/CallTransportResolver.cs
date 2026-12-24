using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal sealed class CallTransportResolver(IEnumerable<ICallTransport> transports) : ICallTransportResolver, ICallTransport
{
    private readonly IReadOnlyList<ICallTransport> _transports = [.. transports];

    public CallTransportKind Kind => Resolve().Kind;

    public bool IsConfigured => _transports.Any(static t => t.IsConfigured);

    public ICallTransport Resolve(CallTransportKind? preferred = null)
    {
        if (preferred is { } kind)
        {
            var match = _transports.FirstOrDefault(t => t.Kind == kind && t.IsConfigured);
            if (match is not null) { return match; }
        }

        return _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.CloudRtc && t.IsConfigured)
            ?? _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.LocalLiveKit && t.IsConfigured)
            ?? _transports.FirstOrDefault(static t => t.Kind == CallTransportKind.MeshDirect && t.IsConfigured)
            ?? throw new InvalidOperationException("No call transport (Cloud RTC, LiveKit, or Mesh) is configured.");
    }

    public Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        => Resolve().ConnectAsync(roomId, participant, ct);

    public Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct)
        => Resolve().DispatchAgentAsync(roomId, brainId, conversationId, ct);

    public Task<AgentDispatchResult> DispatchAgentAsync(
        CallId roomId, string brainId, string conversationId, CallAgentDispatchOptions? options, CancellationToken ct)
        => Resolve().DispatchAgentAsync(roomId, brainId, conversationId, options, ct);
}
