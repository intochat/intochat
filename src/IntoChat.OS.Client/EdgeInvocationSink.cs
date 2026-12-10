using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;

namespace IntoChat.OS.Client;

// The framework proxy's sink over the kernel's gRPC edge: one Call per invocation, the positional arguments as a JSON array.
// It names the contract by its full type name, the name the kernel's capability gate classifies. Post waits for the unary
// call: the gRPC edge has no one-way.
internal sealed class EdgeInvocationSink(NeuronsEdge edge, Type contract) : IInvocationSink
{
    private readonly string _contract = contract.FullName!;

    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var arguments = JsonSerializer.SerializeToUtf8Bytes(call.Arguments, RuntimeProtocol.Json);
        var reply = await edge.Call(_contract, target.FullKey(), call.Method, arguments, cancellationToken).ConfigureAwait(false);
        return reply.Length == 0 ? null : JsonSerializer.Deserialize(reply, CliReplyJsonContext.Default.JsonElement);
    }

    public Task Post(NeuronId target, RuntimeInvocation call) => Invoke(target, call, CancellationToken.None);

    public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        => throw new NotSupportedException($"{call?.Method}: the kernel's gRPC edge has no streaming call.");
}
