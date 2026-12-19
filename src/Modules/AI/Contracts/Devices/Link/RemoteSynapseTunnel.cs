using DigitalBrain;

namespace IntoChat.OS.Modules.Devices.Link;

public sealed record RemoteSynapseCall(string CallId, string Capability, string PayloadJson, bool Streaming, string? TargetMachineId = null);
public sealed record RemoteSynapseResult(string CallId, bool Ok, string? PayloadJson, string? Error);
public sealed record RemoteSynapseChunk(string CallId, long Seq, string? PayloadJson, bool Done, string? Error);

public static class RemoteSynapseCapabilities
{
    public const string Chat = "chat";
    public const string Sandbox = "sandbox";
    public const string Engineering = "engineering";
    public const string PcResource = "pc-resource";
}

public interface IRemoteSynapseTunnel
{
    Task<RemoteSynapseResult> Call(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct);
    IAsyncEnumerable<RemoteSynapseChunk> Stream(BrainId brain, RemoteSynapseCall call, CancellationToken ct);
}
