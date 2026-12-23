using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using IntoChat.Access;
using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host.Orleans;
using IntoChat.Invocation;
using IntoChat.Kernel;
using IntoChat.Rules;

namespace IntoChat.Host.Runtime;

public interface IOrleansNeuronStreamInvoker : IOrleansNeuronInvoker
{
    IAsyncEnumerable<JsonElement> StreamAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}

public sealed class OrleansDigitalBrainNeuronInvoker : IOrleansNeuronStreamInvoker
{
    private readonly IGrainFactory grainFactory;
    private readonly OrleansJsonCodec codec;
    private readonly ISignalStream? signalStream;
    private readonly IHeldSynapses? heldSynapses;
    private readonly HostWireRegistry? wireRegistry;

    public OrleansDigitalBrainNeuronInvoker(
        IGrainFactory grainFactory,
        OrleansJsonCodec codec,
        ISignalStream? signalStream = null,
        IHeldSynapses? heldSynapses = null)
        : this(grainFactory, codec, signalStream, heldSynapses, wireRegistry: null)
    {
    }

    internal OrleansDigitalBrainNeuronInvoker(
        IGrainFactory grainFactory,
        OrleansJsonCodec codec,
        ISignalStream? signalStream,
        IHeldSynapses? heldSynapses,
        HostWireRegistry? wireRegistry)
    {
        this.grainFactory = grainFactory;
        this.codec = codec;
        this.signalStream = signalStream;
        this.heldSynapses = heldSynapses;
        this.wireRegistry = wireRegistry;
    }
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
        if (!HostWireRegistry.IsInActiveTurn && wireRegistry is not null)
        {
            await wireRegistry.DrainBrainAsync(target.Brain, cancellationToken).ConfigureAwait(false);
        }

        var correlationId = Guid.NewGuid().ToString("N");
        var invokeSignal = new OsNeuronRpcInvokeSignal(target, call, correlationId);
        var encoded = codec.EncodeSignal(invokeSignal);

        var grain = grainFactory.GetGrain<INeuronActivationGrain>(target.ToString());
        OrleansTypedPayload[] returned;
        using (HostWireRegistry.EnterTurn())
        {
            returned = await ExecuteGrainAsync(grain, encoded, cancellationToken);
        }

        OsNeuronRpcReplySignal? reply = null;
        for (var i = 0; i < returned.Length; i++)
        {
            var decoded = codec.DecodeSignal(returned[i]);
            if (decoded is OsNeuronRpcReplySignal candidate && string.Equals(candidate.CorrelationId, correlationId, StringComparison.Ordinal))
            {
                reply = candidate;
                continue;
            }

            await PublishAndPropagateSignalAsync(target, decoded, 0, cancellationToken);
        }

        if (!HostWireRegistry.IsInActiveTurn && wireRegistry is not null)
        {
            await wireRegistry.DrainBrainAsync(target.Brain, cancellationToken).ConfigureAwait(false);
        }

        return reply ?? throw new InvalidOperationException(
            $"Neuron '{target}' did not return an RPC reply for '{call.Contract}.{call.Method}'.");
    }

    private async Task PublishAndPropagateSignalAsync(NeuronId source, Signal signal, int hopDepth, CancellationToken cancellationToken)
    {
        var impulse = new Impulse<Signal>(CauseId.New(), source, signal);
        if (heldSynapses is HostInMemoryHeldSynapses held) { held.Record(source.Brain, impulse); }
        if (signalStream is not null)
        {
            await signalStream.PublishAsync(source.Brain, impulse, cancellationToken);
        }

        if (hopDepth >= HostWireRegistry.MaxHopDepth || wireRegistry is null) { return; }
        var targets = wireRegistry.Match(source.Brain, source, signal);
        for (var i = 0; i < targets.Count; i++)
        {
            var subscriber = targets[i];
            wireRegistry.EnqueueDispatch(source.Brain, async () =>
            {
                var encoded = codec.EncodeSignal(signal);
                var grain = grainFactory.GetGrain<INeuronActivationGrain>(subscriber.ToString());
                using var callerScope = EnterReactionCaller(subscriber, source);
                OrleansTypedPayload[] emitted;
                using (HostWireRegistry.EnterTurn())
                {
                    emitted = await grain.ExecuteAsync([encoded], CancellationToken.None).ConfigureAwait(false);
                }

                for (var j = 0; j < emitted.Length; j++)
                {
                    await PublishAndPropagateSignalAsync(subscriber, codec.DecodeSignal(emitted[j]), hopDepth + 1, CancellationToken.None).ConfigureAwait(false);
                }
            });
        }
    }

    private static IDisposable EnterReactionCaller(NeuronId subscriber, NeuronId source)
    {
        var current = OrleansCallerAmbient.Instance.Current;
        var next = current is not null && current.Brain == subscriber.Brain
            ? current.AsReaction()
            : Caller.OfKernel(subscriber.Brain, via: source);
        return OrleansCallerAmbient.Instance.Enter(next);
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
                => ReconstructActivationRefused(reply.ErrorDetail, message),
            "IntoChat.Invocation.BindingException" or nameof(BindingException)
                => new BindingException(message),
            "IntoChat.Capabilities.Http.HostNotAllowedException" or nameof(HostNotAllowedException)
                => ReconstructHostNotAllowed(message),
            "IntoChat.Capabilities.Storage.Confinement.ConfinementDenied" or nameof(ConfinementDenied)
                => ReconstructConfinementDenied(reply.ErrorDetail),
            "IntoChat.Rules.RuleViolationException" or nameof(RuleViolationException)
                => ReconstructRuleViolation(reply.ErrorDetail, message),
            _ => new InvalidOperationException(
                $"Neuron '{target}' failed '{call.Contract}.{call.Method}' ({reply.ErrorType ?? "Error"}): {reply.ErrorMessage}"),
        };
    }

    private static HostNotAllowedException ReconstructHostNotAllowed(string message)
    {
        const string prefix = "http host-not-allowed: ";
        var value = message.StartsWith(prefix, StringComparison.Ordinal) ? message[prefix.Length..] : message;
        var schemeSep = value.IndexOf("://", StringComparison.Ordinal);
        return schemeSep > 0
            ? new HostNotAllowedException(value[(schemeSep + 3)..], value[..schemeSep])
            : new HostNotAllowedException(value);
    }

    private static ConfinementDenied ReconstructConfinementDenied(string? detail)
        => Enum.TryParse<ConfinementReason>(detail, ignoreCase: false, out var reason)
            ? new ConfinementDenied(reason)
            : new ConfinementDenied(ConfinementReason.Outside);

    private static RuleViolationException ReconstructRuleViolation(string? detail, string message)
    {
        if (!string.IsNullOrWhiteSpace(detail))
        {
            try
            {
                if (JsonSerializer.Deserialize(detail, OsRuntimeBridgeJsonContext.Default.Rejected) is { } rejected)
                {
                    return new RuleViolationException(rejected);
                }
            }
            catch (JsonException)
            {
            }
        }

        return new RuleViolationException(new Rejected("rule", ["rule"], [message]));
    }

    private static IntoChat.Units.ActivationRefusedException ReconstructActivationRefused(string? detail, string message)
    {
        if (!string.IsNullOrWhiteSpace(detail))
        {
            return new IntoChat.Units.ActivationRefusedException(detail, message);
        }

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
