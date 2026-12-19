using System.Text.Json;

namespace DigitalBrain.Invocation;

public interface IStreamingBrainTransport : IBrainTransport
{
    IAsyncEnumerable<JsonElement> StreamRemoteAsync(
        NeuronId target,
        RuntimeInvocation call,
        CancellationToken cancellationToken = default);
}
