using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using Grpc.Core;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Client;

/// <summary>One signal a script receives: its id is the brain position, the same on every delivery of it.</summary>
public sealed record ScriptEvent<T>(long Id, string Publisher, T Signal) where T : Signal;

/// <summary>
/// A script's connection to a brain over the kernel's gRPC edge, acting as the app <c>script.{name}</c> for the person its proof
/// names. <see cref="Get{T}()"/> calls a neuron; <see cref="On{T}"/> follows a signal type brain-wide from where this script
/// stopped. The brain keeps that position: an event is acknowledged when the loop asks for the next one, so a script that
/// crashes inside its loop body is handed that event again. Make the body's effect keyed by <see cref="ScriptEvent{T}.Id"/>.
/// </summary>
public sealed class Brain : DigitalBrain.IBrain, IDisposable
{
    private readonly NeuronsEdge _edge;
    private readonly string _brain;
    private readonly string _script;

    /// <summary>Connects as the script <paramref name="script"/>: its position in the brain and its grants are kept under that name.</summary>
    public Brain(string script, Uri? address = null, string? brain = null, CliProof? proof = null)
    {
        _script = IScriptCursor.Name(script);
        static string? Env(string name) => Environment.GetEnvironmentVariable(name);
        _brain = brain ?? Env("INTOCHAT_BRAIN") ?? "owner";
        _edge = new NeuronsEdge(address ??= new Uri(Env("INTOCHAT_BASE") ?? CliProof.DefaultBase), _brain, proof ?? CliProof.From(Env, address), app: "script." + script);
    }

    /// <inheritdoc />
    public BrainId Id => new(_brain);

    /// <summary>The brain this script is connected to.</summary>
    public BrainId BrainId => Id;

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at its <see cref="DefaultNeuronKeyAttribute"/> (or <c>"default"</c> when <typeparamref name="T"/> declares a default neuron type).</summary>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> declares neither a default key nor a default neuron type; call <see cref="Get{T}(string)"/>.</exception>
    public T Get<T>() where T : class
    {
        var type = typeof(T);
        if (!type.IsInterface)
        {
            throw new InvalidOperationException($"{type.Name} is not an interface.");
        }

        if (DefaultNeuronKeyAttribute.Of(type) is { } key)
        {
            return Get<T>(key);
        }

        if (type != typeof(IScreen)
            && !PlainNeuronContracts.IsConnection(type)
            && (DefaultNeuronTypeAttribute.Of(type) is not null || type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false) is not null))
        {
            return Get<T>("default");
        }

        throw new InvalidOperationException($"{type.Name} declares no [DefaultNeuronKey] or [DefaultNeuronType]; pass its key: brain.Get<{type.Name}>(key).");
    }

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at <paramref name="key"/>.</summary>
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
        var relative = key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length
            ? key[prefix.Length..]
            : key;
        return Get<T>(new NeuronId(Id, expectedType, relative));
    }

    /// <inheritdoc />
    public T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{Id}'.", nameof(id));
        }

        return NeuronProxy.Create<T>(id, new EdgeInvocationSink(_edge, typeof(T)));
    }

    /// <inheritdoc />
    public ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("External CLI scripts invoke neuron contracts via Get<T>(); direct journal publishing requires an in-brain neuron host.");
    }

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's position, optionally filtered to a single publisher.</summary>
    public async IAsyncEnumerable<ScriptEvent<T>> On<T>(NeuronId? from = null, [EnumeratorCancellation] CancellationToken ct = default) where T : Signal
    {
        await foreach (var e in On(from, [typeof(T)], ct).WithCancellation(ct))
        {
            yield return new ScriptEvent<T>(e.Id, e.Publisher, (T)e.Signal);
        }
    }

    /// <summary>Multiple signal types in causal journal order on one durable cursor.</summary>
    public IAsyncEnumerable<ScriptEvent<Signal>> On(params Type[] signalTypes)
        => On(from: null, signalTypes);

    /// <summary>Multiple signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public async IAsyncEnumerable<ScriptEvent<Signal>> On(NeuronId? from, Type[] signalTypes, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var (envelope, signal) in StreamDecoded(signalTypes, from?.ToString(), ct).WithCancellation(ct))
        {
            yield return new ScriptEvent<Signal>(envelope.Sequence, envelope.Publisher, signal);
        }
    }

    /// <summary>Two signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public IAsyncEnumerable<ScriptEvent<Signal>> On<T1, T2>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        => On(from, [typeof(T1), typeof(T2)], ct);

    /// <summary>Three signal types in causal journal order on one durable cursor, optionally filtered to a single publisher.</summary>
    public IAsyncEnumerable<ScriptEvent<Signal>> On<T1, T2, T3>(NeuronId? from = null, CancellationToken ct = default)
        where T1 : Signal
        where T2 : Signal
        where T3 : Signal
        => On(from, [typeof(T1), typeof(T2), typeof(T3)], ct);

    async IAsyncEnumerable<DigitalBrain.BrainEvent<TSignal>> DigitalBrain.IBrain.On<TSignal>(
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var serverPublisher = ResolvePublisherFilter(from, out var clientFilter);
        await foreach (var (envelope, signal) in StreamDecoded([typeof(TSignal)], serverPublisher, ct).WithCancellation(ct))
        {
            var publisher = ParsePublisher(envelope.Publisher);
            if (clientFilter is not null && !MatchesPublisher(publisher, clientFilter))
            {
                continue;
            }

            yield return new DigitalBrain.BrainEvent<TSignal>(
                envelope.Sequence,
                publisher,
                string.Empty,
                envelope.ServerTimeMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(envelope.ServerTimeMs) : DateTimeOffset.UtcNow,
                (TSignal)signal);
        }
    }

    async IAsyncEnumerable<DigitalBrain.BrainEvent<Signal>> DigitalBrain.IBrain.On(
        Type[] signalTypes,
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var serverPublisher = ResolvePublisherFilter(from, out var clientFilter);
        await foreach (var (envelope, signal) in StreamDecoded(signalTypes, serverPublisher, ct).WithCancellation(ct))
        {
            var publisher = ParsePublisher(envelope.Publisher);
            if (clientFilter is not null && !MatchesPublisher(publisher, clientFilter))
            {
                continue;
            }

            yield return new DigitalBrain.BrainEvent<Signal>(
                envelope.Sequence,
                publisher,
                string.Empty,
                envelope.ServerTimeMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(envelope.ServerTimeMs) : DateTimeOffset.UtcNow,
                signal);
        }
    }

    private async IAsyncEnumerable<(NeuronsEdge.Envelope Envelope, Signal Signal)> StreamDecoded(
        Type[] signalTypes,
        string? publisher,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signalTypes);
        if (signalTypes.Length == 0)
        {
            throw new ArgumentException("At least one signal type is required.", nameof(signalTypes));
        }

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
        await foreach (var envelope in FollowEnvelopes(aliases, publisher, ct).WithCancellation(ct))
        {
            // A subtype's signal carries its own alias; one followed type takes it, several cannot tell which, so it is skipped.
            if ((typesByAlias.GetValueOrDefault(envelope.Type) ?? (typesByAlias.Count == 1 ? typesByAlias.Values.Single() : null)) is not { } signalType)
            {
                continue;
            }

            var signal = (Signal)RuntimeProtocol.Deserialize(envelope.Payload, signalType)!;
            yield return (envelope, signal);
        }
    }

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
                try
                {
                    if (await events.MoveNext(ct))
                    {
                        next = events.Current;
                    }
                }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested)
                {
                }

                if (next is null)
                {
                    break;
                }

                yield return next;
                // The body finished without throwing: the brain moves this stream's position past the event. If the kernel is
                // away the position stays, and the event comes again after the reconnect.
                try
                {
                    await cursor.Ack(next.Sequence, aliases, publisher);
                }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested)
                {
                    break;
                }
            }

            stream.Dispose();
            // The kernel went away or the stream ended: continue from the position the brain kept.
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private NeuronId ParsePublisher(string raw)
        => NeuronId.TryParse(raw, out var id) ? id : new NeuronId(Id, "unknown", string.IsNullOrWhiteSpace(raw) ? "default" : raw);

    private static string? ResolvePublisherFilter(string? from, out string? clientFilter)
    {
        if (string.IsNullOrWhiteSpace(from))
        {
            clientFilter = null;
            return null;
        }

        if (NeuronId.TryParse(from, out var id))
        {
            clientFilter = null;
            return id.ToString();
        }

        clientFilter = from;
        return null;
    }

    private static bool MatchesPublisher(NeuronId publisher, string from)
        => string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
            || string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal)
            || string.Equals(publisher.FullKey(), from, StringComparison.Ordinal)
            || string.Equals($"{publisher.Type}/{publisher.Key}", from, StringComparison.Ordinal);

    private static string AliasOf(Type type)
        => type.GetCustomAttribute<SignalAttribute>()?.Alias ?? throw new ArgumentException($"{type.Name} is not a [Signal] record.");

    public void Dispose() => _edge.Dispose();

    private static bool Transient(RpcException error) => error.StatusCode is StatusCode.Unavailable or StatusCode.Internal or StatusCode.Unknown or StatusCode.Cancelled;
}
