using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Runtime;

public sealed class LocalDigitalBrainNeuronInvoker(
    IServiceProvider services,
    OsNeuronTypeCatalog catalog,
    InMemoryNeuronRuntime runtime,
    ISignalStream? signalStream = null) : IOrleansNeuronStreamInvoker
{
    private readonly ConcurrentDictionary<NeuronId, SemaphoreSlim> _mountLocks = new();

    public async Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        if (services.GetService<ICallerAmbient>()?.Current is not { RemoteVerified: true }
            && services.GetService<IBrainTransport>() is { } transport
            && transport.IsRemote(target.Brain))
        {
            return await transport.InvokeRemoteAsync(target, call, cancellationToken).ConfigureAwait(false);
        }

        var reply = await ExecuteRpcAsync(target, call, cancellationToken);
        return OrleansDigitalBrainNeuronInvoker.DecodeSingleResult(reply, target, call);
    }

    public async IAsyncEnumerable<JsonElement> StreamAsync(
        NeuronId target,
        RuntimeInvocation call,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        var reply = await ExecuteRpcAsync(target, call, cancellationToken);
        OrleansDigitalBrainNeuronInvoker.ThrowIfFailed(reply, target, call);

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
        if (!HostWireRegistry.IsInActiveTurn && services.GetService<HostWireRegistry>() is { } registry)
        {
            await registry.DrainBrainAsync(target.Brain, cancellationToken).ConfigureAwait(false);
        }

        await EnsureMountedAsync(target, cancellationToken);

        var correlationId = Guid.NewGuid().ToString("N");
        var invokeSignal = new OsNeuronRpcInvokeSignal(target, call, correlationId);
        IReadOnlyList<Signal> returned;
        using (HostWireRegistry.EnterTurn())
        {
            returned = await runtime.ExecuteAsync(target, new Signal[] { invokeSignal }, cancellationToken);
        }

        OsNeuronRpcReplySignal? reply = null;
        for (var i = 0; i < returned.Count; i++)
        {
            var emitted = returned[i];
            if (emitted is OsNeuronRpcReplySignal candidate && string.Equals(candidate.CorrelationId, correlationId, StringComparison.Ordinal))
            {
                reply = candidate;
                continue;
            }

            await PublishAndPropagateSignalAsync(target, emitted, 0, cancellationToken);
        }

        if (!HostWireRegistry.IsInActiveTurn && services.GetService<HostWireRegistry>() is { } postRegistry)
        {
            await postRegistry.DrainBrainAsync(target.Brain, cancellationToken).ConfigureAwait(false);
        }

        return reply ?? throw new InvalidOperationException(
            $"Local neuron '{target}' did not return an RPC reply for '{call.Contract}.{call.Method}'.");
    }

    private async Task PublishAndPropagateSignalAsync(NeuronId source, Signal signal, int hopDepth, CancellationToken cancellationToken)
    {
        if (signalStream is not null)
        {
            var impulse = new Impulse<Signal>(CauseId.New(), source, signal);
            await signalStream.PublishAsync(source.Brain, impulse, cancellationToken);
        }

        if (hopDepth >= HostWireRegistry.MaxHopDepth || services.GetService<HostWireRegistry>() is not { } registry)
        {
            return;
        }

        var targets = registry.Match(source.Brain, source, signal);
        for (var i = 0; i < targets.Count; i++)
        {
            var subscriber = targets[i];
            registry.EnqueueDispatch(source.Brain, async () =>
            {
                await EnsureMountedAsync(subscriber, CancellationToken.None).ConfigureAwait(false);
                using var callerScope = EnterReactionCaller(subscriber, source);
                IReadOnlyList<Signal> forwarded;
                using (HostWireRegistry.EnterTurn())
                {
                    forwarded = await runtime.ExecuteAsync(subscriber, new Signal[] { signal }, CancellationToken.None).ConfigureAwait(false);
                }

                for (var j = 0; j < forwarded.Count; j++)
                {
                    await PublishAndPropagateSignalAsync(subscriber, forwarded[j], hopDepth + 1, CancellationToken.None).ConfigureAwait(false);
                }
            });
        }
    }

    private IDisposable? EnterReactionCaller(NeuronId subscriber, NeuronId source)
    {
        if (services.GetService<ICallerCarrier>() is not { } carrier) { return null; }
        var current = carrier.Current;
        var next = current is not null && current.Brain == subscriber.Brain
            ? current.AsReaction()
            : Caller.OfKernel(subscriber.Brain, via: source);
        return carrier.Enter(next);
    }

    private async Task EnsureMountedAsync(NeuronId target, CancellationToken ct)
    {
        if (runtime.TryGetMountedNeuron(target, out _)) { return; }

        var gate = _mountLocks.GetOrAdd(target, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (runtime.TryGetMountedNeuron(target, out _)) { return; }

            var clrType = catalog.ResolveClass(target.Type)
                ?? throw new InvalidOperationException($"Neuron type '{target.Type}' is not registered in {nameof(OsNeuronTypeCatalog)}.");
            var hosted = catalog.CreateHostedNeuron(services, target, clrType);
            if (!runtime.TryGetMountedNeuron(target, out _))
            {
                try
                {
                    await runtime.MountAsync(hosted, ct);
                }
                catch (InvalidOperationException) when (runtime.TryGetMountedNeuron(target, out _))
                {
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
