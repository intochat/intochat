using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Grpc.Core;
using Polly;
using ProtoSignalEnvelope = IntoChat.Kernel.Platform.Proto.SignalEnvelope;

namespace IntoChat.Client;

public sealed record ScriptEvent<T>(long Id, string Publisher, T Signal) where T : Signal;

public sealed partial class Brain : IBrain, IBrainContractBridge, IDisposable
{
    private readonly NeuronsEdge _edge;
    private readonly string _brain;
    private readonly string _script;
    private readonly TimeProvider _timeProvider;
    private readonly ResiliencePipeline _reconnectPipeline;

    public Brain(string script, Uri? address = null, string? brain = null, CliProof? proof = null, TimeProvider? timeProvider = null, HttpMessageHandler? handler = null)
    {
        _script = IScriptCursor.Name(script);
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        _brain = brain ?? Env("INTOCHAT_BRAIN") ?? "owner";
        _edge = new NeuronsEdge(address ??= new Uri(Env("INTOCHAT_BASE") ?? CliProof.DefaultBase), _brain, proof ?? CliProof.From(Env, address), handler, app: "script." + script);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _reconnectPipeline = NeuronsEdge.CreateReconnectPipeline(_timeProvider);
    }

    public BrainId Id => new(_brain);
    public BrainId BrainId => Id;

    public T Get<T>() where T : class
    {
        var type = typeof(T);
        if (!type.IsInterface) { throw new InvalidOperationException($"{type.Name} is not an interface."); }
        if (DefaultNeuronKeyAttribute.Of(type) is { } key) { return Get<T>(key); }
        if (type != typeof(IScreen)
            && !PlainNeuronContracts.IsConnection(type)
            && (DefaultNeuronTypeAttribute.Of(type) is not null || type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false) is not null))
        {
            return Get<T>("default");
        }

        throw new InvalidOperationException($"{type.Name} declares no [DefaultNeuronKey] or [DefaultNeuronType]; pass its key: brain.Get<{type.Name}>(key).");
    }

    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var contract = typeof(T);
        var expectedType = DefaultNeuronTypeAttribute.Of(contract) ?? NeuronProxy.ContractName(contract);
        if (NeuronId.TryParse(key, out var parsed) && parsed.Brain == Id && string.Equals(parsed.Type, expectedType, StringComparison.Ordinal))
        {
            return Get<T>(parsed);
        }

        var prefix = _brain + "/";
        var relative = key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length ? key[prefix.Length..] : key;
        return Get<T>(new NeuronId(Id, expectedType, relative));
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id) { throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{Id}'.", nameof(id)); }
        return NeuronProxy.Create<T>(id, new EdgeInvocationSink(_edge, typeof(T)));
    }

    public ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("External CLI scripts invoke neuron contracts via Get<T>(); direct journal publishing requires an in-brain neuron host.");
    }

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(CancellationToken ct = default) where T : Signal
        => OnCore<T>(null, null, ct);

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(NeuronId from, CancellationToken ct = default) where T : Signal
        => OnCore<T>(from.ToString(), null, ct);

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(NeuronTarget from, CancellationToken ct = default) where T : Signal
        => OnCore<T>(ResolveTargetPublisher(from), from, ct);

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(INeuron from, CancellationToken ct = default) where T : Signal
    {
        ArgumentNullException.ThrowIfNull(from);
        return OnCore<T>(from.GetPrimaryKeyString(), null, ct);
    }

    public IAsyncEnumerable<ScriptEvent<T>> On<T>(object? from, CancellationToken ct = default) where T : Signal
    {
        var (serverPublisher, targetFilter, stringFilter) = ResolveSourceFilter(from);
        return OnCore<T>(serverPublisher, targetFilter, ct, stringFilter);
    }

    public IAsyncEnumerable<ScriptEvent<Signal>> On(params Type[] signalTypes) => On(from: null, signalTypes);

    public async IAsyncEnumerable<ScriptEvent<Signal>> On(NeuronId? from, Type[] signalTypes, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var (envelope, signal) in StreamDecoded(signalTypes, from?.ToString(), ct).WithCancellation(ct))
        {
            yield return new ScriptEvent<Signal>(envelope.Sequence, envelope.Publisher, signal);
        }
    }

    public IAsyncEnumerable<ScriptEvent<Signal>> On<T1, T2>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal where T2 : Signal => On(from, [typeof(T1), typeof(T2)], ct);

    public IAsyncEnumerable<ScriptEvent<Signal>> On<T1, T2, T3>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal where T2 : Signal where T3 : Signal => On(from, [typeof(T1), typeof(T2), typeof(T3)], ct);

    private async IAsyncEnumerable<ScriptEvent<T>> OnCore<T>(
        string? serverPublisher,
        NeuronTarget? targetFilter,
        [EnumeratorCancellation] CancellationToken ct,
        string? stringFilter = null) where T : Signal
    {
        await foreach (var (envelope, signal) in StreamDecoded([typeof(T)], serverPublisher, ct).WithCancellation(ct))
        {
            if (targetFilter.HasValue || stringFilter is not null)
            {
                var publisher = ParsePublisher(envelope.Publisher);
                if (targetFilter is { } t && !t.Matches(publisher)) { continue; }
                if (stringFilter is not null && !BrainExtensions.MatchesPublisher(publisher, stringFilter)) { continue; }
            }

            yield return new ScriptEvent<T>(envelope.Sequence, envelope.Publisher, (T)signal);
        }
    }

    private async IAsyncEnumerable<(ProtoSignalEnvelope Envelope, Signal Signal)> StreamDecoded(
        Type[] signalTypes,
        string? publisher,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var typesByAlias = NeuronsEdge.BuildAliasMap(signalTypes);
        var aliases = typesByAlias.Keys.ToArray();
        await foreach (var envelope in FollowEnvelopes(aliases, publisher, ct).WithCancellation(ct))
        {
            if ((typesByAlias.GetValueOrDefault(envelope.Type) ?? (typesByAlias.Count == 1 ? typesByAlias.Values.Single() : null)) is not { } signalType)
            {
                continue;
            }

            yield return (envelope, (Signal)RuntimeProtocol.Deserialize(envelope.Payload.Span, signalType)!);
        }
    }

    private async IAsyncEnumerable<ProtoSignalEnvelope> FollowEnvelopes(string[] aliases, string? publisher, [EnumeratorCancellation] CancellationToken ct)
    {
        var cursor = Get<IScriptCursor>(_script);
        while (!ct.IsCancellationRequested)
        {
            var (stream, next) = await _edge.OpenFollowStreamAsync(_reconnectPipeline, _script, aliases, publisher, ct);
            using var _ = stream;
            while (next is not null)
            {
                yield return next;
                if (!await TryAckAsync(cursor, next.Sequence, aliases, publisher, ct)) { break; }
                next = await NeuronsEdge.TryMoveNextAsync(stream.ResponseStream, ct);
            }
        }
    }

    private static async ValueTask<bool> TryAckAsync(IScriptCursor cursor, long sequence, string[] aliases, string? publisher, CancellationToken ct)
    {
        try { await cursor.Ack(sequence, aliases, publisher); return true; }
        catch (RpcException error) when (NeuronsEdge.IsTransient(error) && !ct.IsCancellationRequested) { return false; }
    }

    private NeuronId ParsePublisher(string raw)
        => NeuronId.TryParse(raw, out var id) ? id : new NeuronId(Id, "unknown", string.IsNullOrWhiteSpace(raw) ? "default" : raw);

    public void Dispose() => _edge.Dispose();
}
