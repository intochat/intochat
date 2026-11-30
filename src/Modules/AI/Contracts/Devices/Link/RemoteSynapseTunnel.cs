using DigitalBrain;

namespace IntoChat.OS.Modules.Devices.Link;

// The one authenticated PC <-> cloud tunnel. The transport knows nothing about a capability except its id: each payload is
// the capability's own wire record (DeviceChatJob, ConnectedSandboxRequest, ConnectedEngineeringRequest, PcResourceRequest
// and their answers) carried as JSON text with its shape unchanged. The cloud mirrors these three records while it builds
// against an older OS package; both sides pin the same golden JSON.
public sealed record RemoteSynapseCall(
    string CallId,
    string Capability,
    string PayloadJson,
    bool Streaming,
    string? TargetMachineId = null);

// The unary answer to a call. Ok is false only when the call never produced a payload (refused by the relay, timed out,
// unknown capability); a capability's own refusals travel inside its payload record.
public sealed record RemoteSynapseResult(
    string CallId,
    bool Ok,
    string? PayloadJson,
    string? Error);

// One NDJSON line of a streaming answer; the last line has Done set.
public sealed record RemoteSynapseChunk(
    string CallId,
    long Seq,
    string? PayloadJson,
    bool Done,
    string? Error);

public static class RemoteSynapseCapabilities
{
    public const string Chat = "chat";
    public const string Sandbox = "sandbox";
    public const string Engineering = "engineering";
    public const string PcResource = "pc-resource";
}

// Caller side of the tunnel: dispatches one call to a machine of the brain's circle and answers once (Call) or as a
// chunk stream (Stream). The brain only authenticates a hosted caller (it signs the service assertion); it is never sent
// on the wire, and a device-linked caller's brain is the one its credential names. A unary call's reachWithin bounds
// reaching the PC (the relay answers its headers once the PC has claimed the call); ct bounds the whole call.
public interface IRemoteSynapseTunnel
{
    Task<RemoteSynapseResult> Call(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct);

    IAsyncEnumerable<RemoteSynapseChunk> Stream(BrainId brain, RemoteSynapseCall call, CancellationToken ct);
}
