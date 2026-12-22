using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.OS.Invocation;

namespace IntoChat.OS.Host.Runtime;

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
        await EnsureMountedAsync(target, cancellationToken);

        var correlationId = Guid.NewGuid().ToString("N");
        var invokeSignal = new OsNeuronRpcInvokeSignal(target, call, correlationId);
        var returned = await runtime.ExecuteAsync(target, new Signal[] { invokeSignal }, cancellationToken);

        OsNeuronRpcReplySignal? reply = null;
        for (var i = 0; i < returned.Count; i++)
        {
            var emitted = returned[i];
            if (emitted is OsNeuronRpcReplySignal candidate && string.Equals(candidate.CorrelationId, correlationId, StringComparison.Ordinal))
            {
                reply = candidate;
                continue;
            }

            if (signalStream is not null)
            {
                var impulse = new Impulse<Signal>(CauseId.New(), target, emitted);
                await signalStream.PublishAsync(target.Brain, impulse, cancellationToken);
            }
        }

        return reply ?? throw new InvalidOperationException(
            $"Local neuron '{target}' did not return an RPC reply for '{call.Contract}.{call.Method}'.");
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
            await runtime.MountAsync(hosted, ct);
        }
        finally
        {
            gate.Release();
        }
    }
}
