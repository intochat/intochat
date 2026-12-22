using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.OS.Invocation;
using IntoChat.OS.Kernel.Platform.Proto;

namespace IntoChat.OS.Client;

public sealed partial class Brain
{
    async ValueTask<IReadOnlyList<ISynapse>> IBrain.GetSynapsesAsync(CancellationToken ct)
    {
        var protos = await _edge.GetSynapsesAsync(ct).ConfigureAwait(false);
        return protos.Select(p => (ISynapse)FromSynapseProto(Id, p)).ToArray();
    }

    ValueTask IBrain.MountAsync(INeuron neuron, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot mount neurons directly.");

    ValueTask IBrain.UnmountAsync(NeuronId id, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot unmount neurons directly.");

    async ValueTask IBrain.ConnectAsync(ISynapse synapse, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        _ = await _edge.ConnectSynapseAsync(ToSynapseProto(synapse), ct).ConfigureAwait(false);
    }

    ValueTask IBrain.DisconnectAsync(SynapseId id, CancellationToken ct)
        => _edge.DisconnectSynapseAsync(id.Value, ct);

    async ValueTask<CauseId> IBrain.SendAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var signalType = signal.GetType();
        var signalName = SignalAliasOf(signalType);
        var payloadJson = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(signal, signalType));
        var causeId = await _edge.SendSignalAsync(signalName, payloadJson, ct).ConfigureAwait(false);
        return CauseId.Parse(causeId, CultureInfo.InvariantCulture);
    }

    async ValueTask<Impulse<TReply>> IBrain.AskAsync<TReply>(Signal request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestType = request.GetType();
        var proto = await _edge.AskSignalAsync(
            SignalAliasOf(requestType),
            Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(request, requestType)),
            SignalAliasOf(typeof(TReply)),
            ct).ConfigureAwait(false);
        var reply = (TReply)(RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(proto.PayloadJson), typeof(TReply))
            ?? throw new InvalidOperationException($"Failed to deserialize reply signal '{typeof(TReply).Name}'."));
        return new Impulse<TReply>(CauseId.Parse(proto.CauseId, CultureInfo.InvariantCulture), ParseOptionalNeuronId(proto.SourceNeuronId), reply);
    }

    async IAsyncEnumerable<Impulse<Signal>> IBrain.PropagateAsync(Signal signal, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var signalType = signal.GetType();
        var signalName = SignalAliasOf(signalType);
        var payloadJson = Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(signal, signalType));
        await foreach (var proto in _edge.PropagateSignalAsync(signalName, payloadJson, ct).WithCancellation(ct))
        {
            if (TryDecodeImpulse(proto, out var impulse))
            {
                yield return impulse;
            }
        }
    }

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(CancellationToken ct)
        => FollowImpulsesAsync<TSignal>(NeuronTarget.All, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(NeuronTarget source, CancellationToken ct)
        => FollowImpulsesAsync<TSignal>(source, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(INeuron source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        return FollowImpulsesAsync<TSignal>(source.Id, ct);
    }

    ValueTask IBrain.LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct)
        => _edge.LearnOutcomeAsync(cause.ToString(), outcome.Valence, ct);

    ValueTask IAsyncDisposable.DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private async IAsyncEnumerable<Impulse<TSignal>> FollowImpulsesAsync<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        var serverPublisher = ResolveTargetPublisher(source);
        await foreach (var (envelope, signal) in StreamDecoded([typeof(TSignal)], serverPublisher, ct).WithCancellation(ct))
        {
            var publisher = ParsePublisher(envelope.Publisher);
            if (!source.Matches(publisher)) { continue; }
            var cause = new CauseId((UInt128)Math.Max(1L, envelope.Sequence));
            yield return new Impulse<TSignal>(cause, publisher, (TSignal)signal);
        }
    }

    private string? ResolveTargetPublisher(NeuronTarget target)
        => target.Type is not null && target.Key is not null
            ? new NeuronId(Id, target.Type, target.Key).ToString()
            : null;

    private (string? ServerPublisher, NeuronTarget? TargetFilter, string? StringFilter) ResolveSourceFilter(object? from)
    {
        switch (from)
        {
            case null:
                return (null, null, null);
            case NeuronId id:
                return (id.ToString(), null, null);
            case NeuronTarget target:
                return (ResolveTargetPublisher(target), target, null);
            case INeuron neuron:
                return (neuron.Id.ToString(), null, null);
            case NeuronProxy proxy:
                return (proxy.Target.ToString(), null, null);
            case string text:
                var server = NeuronsEdge.ResolvePublisherFilter(text, out var clientFilter);
                return (server, null, clientFilter);
            default:
                throw new ArgumentException($"Unsupported signal source '{from.GetType().Name}'.", nameof(from));
        }
    }

    private static string SignalAliasOf(Type signalType)
        => signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signalType.FullName ?? signalType.Name;

    private static SynapseProto ToSynapseProto(ISynapse synapse)
        => synapse is WeightedSynapse w
            ? new SynapseProto
            {
                Id = w.Id.Value,
                SourceType = w.Source.Type ?? "*",
                SourceKey = w.Source.Key ?? string.Empty,
                TargetType = w.Target.Type ?? "*",
                TargetKey = w.Target.Key ?? string.Empty,
                BaseWeight = w.BaseWeight,
                PersonalDelta = w.PersonalDelta,
                IsPlastic = w.IsPlastic,
                SignalType = w.SignalType ?? string.Empty,
                KnowledgeId = w.Knowledge?.Value ?? string.Empty,
            }
            : new SynapseProto
            {
                Id = synapse.Id.Value,
                SourceType = synapse.Source.Type ?? "*",
                SourceKey = synapse.Source.Key ?? string.Empty,
                TargetType = synapse.Target.Type ?? "*",
                TargetKey = synapse.Target.Key ?? string.Empty,
                BaseWeight = 1f,
            };

    private static WeightedSynapse FromSynapseProto(BrainId brainId, SynapseProto proto)
    {
        var source = BuildTarget(brainId, proto.SourceType, proto.SourceKey);
        var target = BuildTarget(brainId, proto.TargetType, proto.TargetKey);
        var signalType = string.IsNullOrWhiteSpace(proto.SignalType) ? null : proto.SignalType;
        var knowledge = string.IsNullOrWhiteSpace(proto.KnowledgeId) ? (KnowledgeId?)null : new KnowledgeId(proto.KnowledgeId);
        return new WeightedSynapse(new SynapseId(proto.Id), source, target, proto.BaseWeight, proto.PersonalDelta, proto.IsPlastic, signalType, knowledge);
    }

    private static NeuronTarget BuildTarget(BrainId brainId, string type, string key)
        => string.IsNullOrWhiteSpace(type) || type == "*"
            ? NeuronTarget.All
            : string.IsNullOrWhiteSpace(key)
                ? NeuronTarget.OfType(type)
                : new NeuronId(brainId, type, key);

    private static NeuronId? ParseOptionalNeuronId(string? value)
        => !string.IsNullOrWhiteSpace(value) && NeuronId.TryParse(value, out var parsed) ? parsed : null;

    private static bool TryDecodeImpulse(BrainImpulseProto proto, out Impulse<Signal> impulse)
    {
        impulse = default;
        var type = ResolveSignalTypeByName(proto.SignalName);
        if (type is null || RuntimeProtocol.Deserialize(Encoding.UTF8.GetBytes(proto.PayloadJson), type) is not Signal decoded)
        {
            return false;
        }

        impulse = new Impulse<Signal>(CauseId.Parse(proto.CauseId, CultureInfo.InvariantCulture), ParseOptionalNeuronId(proto.SourceNeuronId), decoded);
        return true;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Signal types in contract assemblies are preserved at compile time by OsAotPreservationGenerator.")]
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
