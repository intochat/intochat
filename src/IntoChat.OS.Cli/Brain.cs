using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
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
    // The surface's own options (NeuronSurface): web defaults, enums as numbers.
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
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
        var proxy = DispatchProxy.Create<T, EdgeProxy>();
        ((EdgeProxy)(object)proxy).Bind(this, typeof(T), $"{_brain}/{key}");
        return proxy;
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

    // Each contract method call is one Call over the edge: named arguments in, the JSON result read as the method's return type.
    internal class EdgeProxy : DispatchProxy
    {
        private static readonly MethodInfo Typed = typeof(EdgeProxy).GetMethod(nameof(CallTyped), BindingFlags.NonPublic | BindingFlags.Instance)!;
        private Brain _brain = null!;
        private Type _contract = null!;
        private string _key = "";

        internal void Bind(Brain brain, Type contract, string key) => (_brain, _contract, _key) = (brain, contract, key);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(method);
            var named = new Dictionary<string, object?>(StringComparer.Ordinal);
            var parameters = method.GetParameters();
            var ct = CancellationToken.None;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType == typeof(CancellationToken)) { ct = (CancellationToken)args![i]!; continue; }
                named[parameters[i].Name!] = args?[i];
            }
            var arguments = JsonSerializer.SerializeToUtf8Bytes(named, Json);
            var reply = _brain._edge.Call(_contract.FullName!, _key, method.Name, arguments, ct);
            return method.ReturnType.IsGenericType
                ? Typed.MakeGenericMethod(method.ReturnType.GetGenericArguments()[0]).Invoke(this, [reply])
                : reply;
        }

        private async Task<TResult> CallTyped<TResult>(Task<byte[]> reply)
        {
            var json = await reply.ConfigureAwait(false);
            return json.Length == 0 ? default! : JsonSerializer.Deserialize<TResult>(json, Json)!;
        }
    }
}
