using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain;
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
        _edge = new NeuronsEdge(address ?? new Uri(Env("INTOCHAT_BASE") ?? CliOptions.DefaultBase), _brain, proof ?? CliProof.From(Env), app: "script." + script);
    }

    /// <summary>A typed proxy for the neuron behind <typeparamref name="T"/> at <paramref name="key"/>.</summary>
    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return NeuronProxy.Create<T>(new NeuronId(new BrainId(_brain), NeuronProxy.ContractName(typeof(T)), key), new EdgeInvocationSink(_edge, typeof(T)));
    }

    /// <summary>Every <typeparamref name="T"/> the brain publishes after this script's position, from publishers it is granted.</summary>
    public async IAsyncEnumerable<BrainEvent<T>> On<T>([EnumeratorCancellation] CancellationToken ct = default) where T : Signal
    {
        var alias = typeof(T).GetCustomAttribute<SignalAttribute>()?.Alias ?? throw new ArgumentException($"{typeof(T).Name} is not a [Signal] record.");
        var cursor = Get<IScriptCursor>(_script);
        while (true)
        {
            var stream = _edge.Follow(_script, [alias], ct);
            var events = stream.ResponseStream;
            while (true)
            {
                NeuronsEdge.Envelope? next = null;
                try { if (await events.MoveNext(ct)) { next = events.Current; } }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested) { }
                if (next is null) { break; }
                var signal = (T)RuntimeProtocol.Deserialize(next.Payload, typeof(T))!;
                yield return new BrainEvent<T>(next.Sequence, next.Publisher, signal);
                // The body finished without throwing: the brain moves this script's position past the event. If the kernel is
                // away the position stays, and the event comes again after the reconnect.
                try { await cursor.Ack(next.Sequence); }
                catch (RpcException error) when (Transient(error) && !ct.IsCancellationRequested) { break; }
            }
            stream.Dispose();
            // The kernel went away or the stream ended: continue from the position the brain kept.
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    public void Dispose() => _edge.Dispose();

    private static bool Transient(RpcException error) => error.StatusCode is StatusCode.Unavailable or StatusCode.Internal or StatusCode.Unknown or StatusCode.Cancelled;
}
