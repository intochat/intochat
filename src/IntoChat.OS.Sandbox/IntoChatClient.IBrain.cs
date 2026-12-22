using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.OS.Invocation;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox;

public sealed partial class IntoChatClient
{
    async ValueTask<IReadOnlyList<ISynapse>> IBrain.GetSynapsesAsync(CancellationToken ct)
    {
        using var response = await SendKernelRequestAsync(HttpMethod.Get, "/edge/sandbox/brain/synapses", ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/synapses", ct, _logger).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var wires = JsonSerializer.Deserialize(json, SandboxWireJsonContext.Default.SandboxSynapseWireArray) ?? [];
        return wires.Select(w => (ISynapse)FromSynapseWire(_neuronBrainId, w)).ToArray();
    }

    ValueTask IBrain.MountAsync(INeuron neuron, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot mount or unmount in-silo neurons directly.");

    ValueTask IBrain.UnmountAsync(NeuronId id, CancellationToken ct)
        => throw new NotSupportedException("Sandbox scripts cannot mount or unmount in-silo neurons directly.");

    async ValueTask IBrain.ConnectAsync(ISynapse synapse, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        var wire = ToSynapseWire(synapse);
        using var response = await SendKernelPostAsync("/edge/sandbox/brain/synapses", wire, SandboxWireJsonContext.Default.SandboxSynapseWire, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/synapses", ct, _logger).ConfigureAwait(false);
    }

    async ValueTask IBrain.DisconnectAsync(SynapseId id, CancellationToken ct)
    {
        var path = $"/edge/sandbox/brain/synapses/{Uri.EscapeDataString(id.Value)}";
        using var response = await SendKernelRequestAsync(HttpMethod.Delete, path, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, path, ct, _logger).ConfigureAwait(false);
    }

    async ValueTask<CauseId> IBrain.SendAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var signalType = signal.GetType();
        var requestBody = new SandboxSignalRequest(SignalAliasOf(signalType), JsonSerializer.Serialize(signal, signalType, RuntimeProtocol.OptionsFor(signalType)));
        using var response = await SendKernelPostAsync("/edge/sandbox/brain/send", requestBody, SandboxWireJsonContext.Default.SandboxSignalRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/send", ct, _logger).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var ack = JsonSerializer.Deserialize(json, SandboxWireJsonContext.Default.SandboxSignalAckWire);
        if (ack is not null && !string.IsNullOrWhiteSpace(ack.CauseId) && CauseId.TryParse(ack.CauseId, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        var seq = Interlocked.Increment(ref _nextSignalSequence);
        return new CauseId((UInt128)Math.Max(1L, seq));
    }

    async ValueTask<Impulse<TReply>> IBrain.AskAsync<TReply>(Signal request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestType = request.GetType();
        var body = new SandboxAskWireRequest(SignalAliasOf(requestType), JsonSerializer.Serialize(request, requestType, RuntimeProtocol.OptionsFor(requestType)), SignalAliasOf(typeof(TReply)));
        using var response = await SendKernelPostAsync("/edge/sandbox/brain/ask", body, SandboxWireJsonContext.Default.SandboxAskWireRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/ask", ct, _logger).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var wire = JsonSerializer.Deserialize(json, SandboxWireJsonContext.Default.SandboxImpulseWire)
            ?? throw new InvalidOperationException("Kernel returned an empty AskAsync impulse.");
        var reply = (TReply)(JsonSerializer.Deserialize(wire.PayloadJson, typeof(TReply), RuntimeProtocol.OptionsFor(typeof(TReply)))
            ?? throw new InvalidOperationException($"Failed to deserialize reply signal '{typeof(TReply).Name}'."));
        return new Impulse<TReply>(CauseId.Parse(wire.CauseId, CultureInfo.InvariantCulture), ParseOptionalNeuronId(wire.SourceNeuronId), reply);
    }

    async IAsyncEnumerable<Impulse<Signal>> IBrain.PropagateAsync(Signal signal, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var signalType = signal.GetType();
        var requestBody = new SandboxSignalRequest(SignalAliasOf(signalType), JsonSerializer.Serialize(signal, signalType, RuntimeProtocol.OptionsFor(signalType)));
        using var response = await SendKernelPostAsync("/edge/sandbox/brain/propagate", requestBody, SandboxWireJsonContext.Default.SandboxSignalRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/propagate", ct, _logger).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var wires = JsonSerializer.Deserialize(json, SandboxWireJsonContext.Default.SandboxImpulseWireArray) ?? [];
        foreach (var wire in wires)
        {
            if (TryDecodeImpulse(wire, out var impulse))
            {
                yield return impulse;
            }
        }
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

    async ValueTask IBrain.LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct)
    {
        var body = new SandboxLearnWireRequest(cause.ToString(), outcome.Valence);
        using var response = await SendKernelPostAsync("/edge/sandbox/brain/learn", body, SandboxWireJsonContext.Default.SandboxLearnWireRequest, HttpCompletionOption.ResponseContentRead, null, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "/edge/sandbox/brain/learn", ct, _logger).ConfigureAwait(false);
    }

    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;

    private Task<HttpResponseMessage> SendKernelRequestAsync(HttpMethod method, string relativePath, CancellationToken ct)
    {
        var endpoint = new Uri(Volatile.Read(ref _kernelBaseUri).ToString().TrimEnd('/') + relativePath, UriKind.Absolute);
        var request = new HttpRequestMessage(method, endpoint);
        var token = Volatile.Read(ref _appToken);
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.TryAddWithoutValidation("X-App-Token", token);
        }

        request.Headers.TryAddWithoutValidation("X-Brain-Id", BrainId);
        request.Headers.TryAddWithoutValidation("X-App-Key", AppKey);
        return _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
    }

    private async IAsyncEnumerable<Impulse<TSignal>> StreamImpulsesAsync<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        var from = source.Type is not null && source.Key is not null
            ? new NeuronId(_neuronBrainId, source.Type, source.Key).ToString()
            : null;
        await foreach (var evt in StreamTypedSignalsAsync<TSignal>(from, ct).WithCancellation(ct))
        {
            if (!source.Matches(evt.Publisher)) { continue; }
            var cause = new CauseId((UInt128)Math.Max(1L, evt.Sequence));
            yield return new Impulse<TSignal>(cause, evt.Publisher, evt.Signal);
        }
    }

    private static SandboxSynapseWire ToSynapseWire(ISynapse synapse)
        => synapse is WeightedSynapse w
            ? new(w.Id.Value, w.Source.Type ?? "*", w.Source.Key, w.Target.Type ?? "*", w.Target.Key, w.BaseWeight, w.PersonalDelta, w.IsPlastic, w.SignalType, w.Knowledge?.Value)
            : new(synapse.Id.Value, synapse.Source.Type ?? "*", synapse.Source.Key, synapse.Target.Type ?? "*", synapse.Target.Key, 1f, 0f, false, null, null);

    private static WeightedSynapse FromSynapseWire(BrainId brainId, SandboxSynapseWire wire)
    {
        var source = BuildTarget(brainId, wire.SourceType, wire.SourceKey);
        var target = BuildTarget(brainId, wire.TargetType, wire.TargetKey);
        var knowledge = string.IsNullOrWhiteSpace(wire.KnowledgeId) ? (KnowledgeId?)null : new KnowledgeId(wire.KnowledgeId);
        return new WeightedSynapse(new SynapseId(wire.Id), source, target, wire.BaseWeight, wire.PersonalDelta, wire.IsPlastic, wire.SignalType, knowledge);
    }

    private static NeuronTarget BuildTarget(BrainId brainId, string type, string? key)
        => string.IsNullOrWhiteSpace(type) || type == "*"
            ? NeuronTarget.All
            : string.IsNullOrWhiteSpace(key)
                ? NeuronTarget.OfType(type)
                : new NeuronId(brainId, type, key);

    private static NeuronId? ParseOptionalNeuronId(string? value)
        => !string.IsNullOrWhiteSpace(value) && NeuronId.TryParse(value, out var parsed) ? parsed : null;

    private static bool TryDecodeImpulse(SandboxImpulseWire wire, out Impulse<Signal> impulse)
    {
        impulse = default;
        var type = ResolveSignalTypeByName(wire.SignalName);
        if (type is null || JsonSerializer.Deserialize(wire.PayloadJson, type, RuntimeProtocol.OptionsFor(type)) is not Signal decoded)
        {
            return false;
        }

        impulse = new Impulse<Signal>(CauseId.Parse(wire.CauseId, CultureInfo.InvariantCulture), ParseOptionalNeuronId(wire.SourceNeuronId), decoded);
        return true;
    }

    private static Type? ResolveSignalTypeByName(string signalName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible) { continue; }
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.OfType<Type>().ToArray(); }
            foreach (var t in types)
            {
                if (!t.IsClass || t.IsAbstract || !typeof(Signal).IsAssignableFrom(t)) { continue; }
                var alias = t.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias;
                if (string.Equals(alias, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.FullName ?? t.Name, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.FullName, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Name, signalName, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
        }

        return null;
    }
}
