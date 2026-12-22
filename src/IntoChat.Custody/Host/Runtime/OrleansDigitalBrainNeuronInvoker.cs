using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Kernel;

namespace IntoChat.Host.Runtime;

public interface IOrleansNeuronStreamInvoker : IOrleansNeuronInvoker
{
    IAsyncEnumerable<JsonElement> StreamAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}

public sealed class OrleansDigitalBrainNeuronInvoker(
    IGrainFactory grainFactory,
    OrleansJsonCodec codec,
    ISignalStream? signalStream = null,
    IHeldSynapses? heldSynapses = null) : IOrleansNeuronStreamInvoker
{
    public async Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        var reply = await ExecuteRpcAsync(target, call, cancellationToken);
        return DecodeSingleResult(reply, target, call);
    }

    public async IAsyncEnumerable<JsonElement> StreamAsync(
        NeuronId target,
        RuntimeInvocation call,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        var reply = await ExecuteRpcAsync(target, call, cancellationToken);
        ThrowIfFailed(reply, target, call);

        if (reply.StreamItemsUtf8 is { Length: > 0 } items)
        {
            for (var i = 0; i < items.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return JsonElement.Parse(items[i]);
            }

            yield break;
        }

        if (reply.ResultUtf8 is { Length: > 0 } single)
        {
            yield return JsonElement.Parse(single);
        }
    }

    private async Task<OsNeuronRpcReplySignal> ExecuteRpcAsync(
        NeuronId target,
        RuntimeInvocation call,
        CancellationToken cancellationToken)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        var invokeSignal = new OsNeuronRpcInvokeSignal(target, call, correlationId);
        var encoded = codec.EncodeSignal(invokeSignal);

        var grain = grainFactory.GetGrain<INeuronActivationGrain>(target.ToString());
        var returned = await ExecuteGrainAsync(grain, encoded, cancellationToken);

        OsNeuronRpcReplySignal? reply = null;
        for (var i = 0; i < returned.Length; i++)
        {
            var decoded = codec.DecodeSignal(returned[i]);
            if (decoded is OsNeuronRpcReplySignal candidate && string.Equals(candidate.CorrelationId, correlationId, StringComparison.Ordinal))
            {
                reply = candidate;
                continue;
            }

            var impulse = new Impulse<Signal>(CauseId.New(), target, decoded);
            if (heldSynapses is HostInMemoryHeldSynapses held) { held.Record(target.Brain, impulse); }
            if (signalStream is not null)
            {
                await signalStream.PublishAsync(target.Brain, impulse, cancellationToken);
            }
        }

        return reply ?? throw new InvalidOperationException(
            $"Neuron '{target}' did not return an RPC reply for '{call.Contract}.{call.Method}'.");
    }

    private static Task<OrleansTypedPayload[]> ExecuteGrainAsync(
        INeuronActivationGrain grain,
        OrleansTypedPayload encoded,
        CancellationToken cancellationToken)
        => grain.ExecuteAsync([encoded], cancellationToken);

    internal static JsonElement? DecodeSingleResult(OsNeuronRpcReplySignal reply, NeuronId target, RuntimeInvocation call)
    {
        ThrowIfFailed(reply, target, call);
        return reply.ResultUtf8 is { Length: > 0 } utf8 ? JsonElement.Parse(utf8) : null;
    }

    internal static void ThrowIfFailed(OsNeuronRpcReplySignal reply, NeuronId target, RuntimeInvocation call)
    {
        if (reply.Succeeded) { return; }
        var message = string.IsNullOrWhiteSpace(reply.ErrorMessage)
            ? $"Neuron '{target}' failed '{call.Contract}.{call.Method}' ({reply.ErrorType ?? "Error"})."
            : reply.ErrorMessage;

        throw reply.ErrorType switch
        {
            "System.UnauthorizedAccessException" or nameof(UnauthorizedAccessException)
                => new UnauthorizedAccessException(message),
            "System.ArgumentNullException" or nameof(ArgumentNullException)
                => new ArgumentNullException(null, message),
            "System.ArgumentOutOfRangeException" or nameof(ArgumentOutOfRangeException)
                => new ArgumentOutOfRangeException(null, message),
            "System.ArgumentException" or nameof(ArgumentException)
                => new ArgumentException(message),
            "System.Collections.Generic.KeyNotFoundException" or nameof(KeyNotFoundException)
                => new KeyNotFoundException(message),
            "System.NotSupportedException" or nameof(NotSupportedException)
                => new NotSupportedException(message),
            "System.OperationCanceledException" or nameof(OperationCanceledException)
                => new OperationCanceledException(message),
            "System.Threading.Tasks.TaskCanceledException" or nameof(TaskCanceledException)
                => new TaskCanceledException(message),
            "System.TimeoutException" or nameof(TimeoutException)
                => new TimeoutException(message),
            "System.InvalidOperationException" or nameof(InvalidOperationException)
                => new InvalidOperationException(message),
            "IntoChat.Units.ActivationRefusedException" or nameof(IntoChat.Units.ActivationRefusedException)
                => ReconstructActivationRefused(message),
            "IntoChat.Invocation.BindingException" or nameof(BindingException)
                => new BindingException(message),
            _ => new InvalidOperationException(
                $"Neuron '{target}' failed '{call.Contract}.{call.Method}' ({reply.ErrorType ?? "Error"}): {reply.ErrorMessage}"),
        };
    }

    private static IntoChat.Units.ActivationRefusedException ReconstructActivationRefused(string message)
    {
        const string prefix = "The activation was refused: ";
        if (message.StartsWith(prefix, StringComparison.Ordinal) && message.EndsWith('.'))
        {
            var reason = message[prefix.Length..^1];
            if (!string.IsNullOrWhiteSpace(reason))
            {
                return new IntoChat.Units.ActivationRefusedException(reason, message);
            }
        }

        return new IntoChat.Units.ActivationRefusedException(IntoChat.Units.ActivationRefusedException.Unspecified, message);
    }
}
