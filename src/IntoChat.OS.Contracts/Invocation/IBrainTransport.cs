using System.Text.Json;

namespace IntoChat.OS.Invocation;

public interface IBrainTransport
{
    bool IsRemote(BrainId brain);

    Task<JsonElement?> InvokeRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default);

    Task PostRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default);
}
