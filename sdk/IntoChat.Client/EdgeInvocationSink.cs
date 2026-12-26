using System.Text.Json;
using DigitalBrain;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Client;

internal sealed class EdgeInvocationSink(NeuronsEdge edge, Type contract) : IInvocationSink
{
    private readonly string _contract = contract.FullName!;

    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var arguments = JsonSerializer.SerializeToUtf8Bytes(call.Arguments, CliReplyJsonContext.Default.JsonElementArray);
        var reply = await edge.Call(_contract, target.FullKey(), call.Method, arguments, cancellationToken).ConfigureAwait(false);
        return reply.Length == 0 ? null : JsonSerializer.Deserialize(reply, CliReplyJsonContext.Default.JsonElement);
    }

    public Task Post(NeuronId target, RuntimeInvocation call) => Invoke(target, call, CancellationToken.None);

    public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        => throw new NotSupportedException($"{call?.Method}: the kernel's gRPC edge has no streaming call.");
}
