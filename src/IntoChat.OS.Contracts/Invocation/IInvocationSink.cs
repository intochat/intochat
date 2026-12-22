using System.Text.Json;

namespace IntoChat.OS.Invocation;

public interface IInvocationSink
{
    Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);

    Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, TimeSpan? timeout, CancellationToken cancellationToken)
        => Invoke(target, call, cancellationToken);

    Task Post(NeuronId target, RuntimeInvocation call);

    IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}
