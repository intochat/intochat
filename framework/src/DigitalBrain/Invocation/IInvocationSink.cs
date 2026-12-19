using System.Text.Json;

namespace DigitalBrain.Invocation;

public interface IInvocationSink
{
    Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);

    Task Post(NeuronId target, RuntimeInvocation call);

    IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}
