using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Access;

namespace DigitalBrain.Invocation;

public interface IBrainTransport
{
    bool IsRemote(BrainId brain);

    Task<JsonElement?> InvokeRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default);

    Task PostRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default);
}
