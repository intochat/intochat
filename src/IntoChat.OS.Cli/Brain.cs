using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using Grpc.Core;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Cli;

/// <summary>One signal a script receives: its id is the brain position, the same on every delivery of it.</summary>
public sealed record BrainEvent<T>(long Id, string Publisher, T Signal) where T : Signal;

/// <summary>
/// A script's connection to a brain over the kernel's gRPC edge, acting as the app <c>script.{name}</c> for the person its proof
/// names. <see cref="Get{T}"/> calls a neuron; <see cref="On{T}"/> follows a signal type brain-wide from where this script
/// stopped. The brain keeps that position: an event is acknowledged when the loop asks for the next one, so a script that
/// crashes inside its loop body is handed that event again. Make the body's effect keyed by <see cref="BrainEvent{T}.Id"/>.
/// </summary>
public sealed class Brain : IDisposable
{
    private readonly NeuronsEdge _edge;
    private readonly string _brain;
    private readonly string _script;

    /// <summary>Connects as the script <paramref name="script"/>: its position in the brain and its grants are kept under that name.</summary>
    public Brain(string script, Uri? address = null, string? brain = null, CliProof? proof = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(script);
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        _script = script;
        _brain = brain ?? Env("INTOCHAT_BRAIN") ?? "owner";
        _edge = new NeuronsEdge(address ??= new Uri(Env("INTOCHAT_BASE") ?? CliOptions.DefaultBase), _brain, proof ?? CliProof.From(Env, address), app: "script." + script);
    }

    /// <summary>The brain this script is connected to.</summary>
    public BrainId BrainId => new(_brain);

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at its <see cref="DefaultNeuronKeyAttribute"/> key.</summary>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> declares no default key; call <see cref="Get{T}(string)"/>.</exception>
    public T Get<T>() where T : class => Get<T>(DefaultNeuronKeyAttribute.Of(typeof(T))
        ?? throw new InvalidOperationException($"{typeof(T).Name} declares no [DefaultNeuronKey]; pass its key: brain.Get<{typeof(T).Name}>(key)."));

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at <paramref name="key"/>.</summary>
    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return NeuronProxy.Create<T>(new NeuronId(new BrainId(_brain), NeuronProxy.ContractName(typeof(T)), key), new EdgeInvocationSink(_edge, typeof(T)));
    }

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's position, optionally filtered to a single publisher.</summary>
    public async IAsyncEnumerable<BrainEvent<T>> On<T>(NeuronId? from = null, [EnumeratorCancellation] CancellationToken ct = default) where T : Signal
    {
        var alias = AliasOf(typeof(T));
        var publisher = from?.ToString();
        await foreach (var envelope in FollowEnvelopes([alias], publisher, ct))
        {
            var signal = (T)RuntimeProtocol.Deserialize(envelope.Payload, typeof(T))!;
            yield return new BrainEvent<T>(envelope.Sequence, envelope.Publisher, signal);
        }
    }

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's position, optionally filtered to a single publisher NeuronId string.</summary>
    public IAsyncEnumerable<BrainEvent<T>> On<T>(string? from, CancellationToken ct = default) where T : Signal
        => On<T>(ParsePublisher(from), ct);

    /// <summary>Multiple signal types in causal journal order on one durable cursor.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On(params Type[] signalTypes)
        => On(from: (NeuronId?)null, signalTypes, ct: default);

    /// <summary>Multiple signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On(string? from, Type[] signalTypes, CancellationToken ct = default)
        => On(ParsePublisher(from), signalTypes, ct);

    /// <summary>Multiple signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public async IAsyncEnumerable<BrainEvent<Signal>> On(NeuronId? from, Type[] signalTypes, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        if (signalTypes.Length == 0) { throw new ArgumentException("At least one signal type is required.", nameof(signalTypes)); }
        var typesByAlias = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in signalTypes)
        {
            if (type is null || !typeof(Signal).IsAssignableFrom(type))
            {
                throw new ArgumentException($"{type?.Name ?? "null"} is not a Signal type.", nameof(signalTypes));
            }
            typesByAlias[AliasOf(type)] = type;
        }
        var aliases = typesByAlias.Keys.ToArray();
        var publisher = from?.ToString();
        await foreach (var envelope in FollowEnvelopes(aliases, publisher, ct))
        {
            var signalType = typesByAlias.GetValueOrDefault(envelope.Type) ?? signalTypes[0];
            var signal = (Signal)RuntimeProtocol.Deserialize(envelope.Payload, signalType)!;
            yield return new BrainEvent<Signal>(envelope.Sequence, envelope.Publisher, signal);
        }
    }

    /// <summary>Two signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On(from, [typeof(T1), typeof(T2)], ct);

    /// <summary>Two signal types in causal journal order on one durable cursor, optionally filtered to a single publisher NeuronId string.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2>(string? from, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On(ParsePublisher(from), [typeof(T1), typeof(T2)], ct);

    /// <summary>Three signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On(from, [typeof(T1), typeof(T2), typeof(T3)], ct);

    /// <summary>Three signal types in causal journal order on one durable cursor, optionally filtered to a single publisher NeuronId string.</summary>
    public IAsyncEnumerable<BrainEvent<Signal>> On<T1, T2, T3>(string? from, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On(ParsePublisher(from), [typeof(T1), typeof(T2), typeof(T3)], ct);

    private async IAsyncEnumerable<NeuronsEdge.Envelope> FollowEnvelopes(string[] aliases, string? publisher, [EnumeratorCancellation] CancellationToken ct)
    {
        var cursor = Get<IScriptCursor>(_script);
        while (true)
        {
            var stream = _edge.Follow(_script, aliases, publisher, ct);
            var events = stream.ResponseStream;
            while (true)
            {
                NeuronsEdge.Envelope? next = null;
                try { if (await events.MoveNext(ct)) { next = events.Current; } }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested) { }
                if (next is null) { break; }
                yield return next;
                // The body finished without throwing: the brain moves this script's position past the event. If the kernel is
                // away the position stays, and the event comes again after the reconnect.
                try { await cursor.Ack(next.Sequence, publisher); }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested) { break; }
            }
            stream.Dispose();
            // The kernel went away or the stream ended: continue from the position the brain kept.
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private static string AliasOf(Type type)
        => type.GetCustomAttribute<SignalAttribute>()?.Alias ?? throw new ArgumentException($"{type.Name} is not a [Signal] record.");

    private static NeuronId? ParsePublisher(string? from)
    {
        if (string.IsNullOrWhiteSpace(from)) { return null; }
        return NeuronId.TryParse(from, out var id)
            ? id
            : throw new ArgumentException($"'{from}' is not a valid NeuronId.", nameof(from));
    }

    public void Dispose() => _edge.Dispose();

    private static bool Transient(RpcException error) => error.StatusCode is StatusCode.Unavailable or StatusCode.Internal or StatusCode.Unknown or StatusCode.Cancelled;
}
