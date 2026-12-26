using IntoChat.Sdk.Cloud.Devices;
namespace IntoChat.Sdk.Cloud.Link;

public interface IRemoteSynapseTunnel
{
    Task<RemoteSynapseResult> Call(BrainId brain, RemoteSynapseCall call, TimeSpan? reachWithin, CancellationToken ct);
    IAsyncEnumerable<RemoteSynapseChunk> Stream(BrainId brain, RemoteSynapseCall call, CancellationToken ct);
}
