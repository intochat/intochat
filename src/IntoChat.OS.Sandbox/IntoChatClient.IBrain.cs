using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox;

public sealed partial class IntoChatClient
{
    ValueTask<IReadOnlyList<ISynapse>> IBrain.GetSynapsesAsync(CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot inspect brain synapses directly.");

    ValueTask IBrain.MountAsync(INeuron neuron, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot mount neurons directly.");

    ValueTask IBrain.UnmountAsync(NeuronId id, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot unmount neurons directly.");

    ValueTask IBrain.ConnectAsync(ISynapse synapse, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot connect synapses directly.");

    ValueTask IBrain.DisconnectAsync(SynapseId id, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot disconnect synapses directly.");

    async ValueTask<CauseId> IBrain.SendAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var signalType = signal.GetType();
        var signalName = SignalAliasOf(signalType);
        var payloadJson = JsonSerializer.Serialize(signal, signalType, RuntimeProtocol.OptionsFor(signalType));
        var requestBody = new SandboxSignalRequest(signalName, payloadJson);
        using var response = await SendKernelPostAsync("/edge/sandbox/signals", requestBody, SandboxWireJsonContext.Default.SandboxSignalRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/signals", ct, _logger).ConfigureAwait(false);
        var seq = Interlocked.Increment(ref _nextSignalSequence);
        return new CauseId((UInt128)Math.Max(1L, seq));
    }

    ValueTask<Impulse<TReply>> IBrain.AskAsync<TReply>(Signal request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("Sandbox scripts invoke neuron contracts via Get<T>(); direct AskAsync is not supported over the sandbox bridge.");
    }

    IAsyncEnumerable<Impulse<Signal>> IBrain.PropagateAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("Sandbox scripts invoke neuron contracts via Get<T>(); direct PropagateAsync is not supported over the sandbox bridge.");
    }

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(CancellationToken ct)
        => StreamImpulsesAsync<TSignal>(NeuronTarget.All, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(NeuronTarget source, CancellationToken ct)
        => StreamImpulsesAsync<TSignal>(source, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(INeuron source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        return StreamImpulsesAsync<TSignal>(source.Id, ct);
    }

    ValueTask IBrain.LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot invoke LearnAsync directly.");

    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;

    private async IAsyncEnumerable<Impulse<TSignal>> StreamImpulsesAsync<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        string? from = source.Type is not null && source.Key is not null
            ? new NeuronId(_neuronBrainId, source.Type, source.Key).ToString()
            : null;
        await foreach (var evt in StreamTypedSignalsAsync<TSignal>(from, ct).WithCancellation(ct))
        {
            if (!source.Matches(evt.Publisher)) { continue; }
            var cause = new CauseId((UInt128)Math.Max(1L, evt.Sequence));
            yield return new Impulse<TSignal>(cause, evt.Publisher, evt.Signal);
        }
    }
}
