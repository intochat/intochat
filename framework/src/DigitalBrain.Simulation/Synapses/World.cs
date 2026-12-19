using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Invocation;

namespace DigitalBrain.Testing.Synapses;

public sealed class World
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Slot, string Operation), Func<JsonElement, WorldAnswer>> _scripts = new();
    private readonly List<WorldCall> _calls = [];

    public IReadOnlyList<WorldCall> Calls
    {
        get { lock (_gate) { return [.. _calls]; } }
    }

    public World On(string slot, string operation, params WorldAnswer[] answers)
    {
        ArgumentException.ThrowIfNullOrEmpty(slot);
        ArgumentException.ThrowIfNullOrEmpty(operation);
        ArgumentNullException.ThrowIfNull(answers);
        if (answers.Length == 0) { throw new ArgumentException("At least one answer is required.", nameof(answers)); }

        var copy = answers.ToArray();
        var index = 0;
        lock (_gate)
        {
            _scripts[(slot, operation)] = _ => copy[index < copy.Length - 1 ? index++ : copy.Length - 1];
        }
        return this;
    }

    public World On(string slot, string operation, Func<JsonElement, WorldAnswer> answer)
    {
        ArgumentException.ThrowIfNullOrEmpty(slot);
        ArgumentException.ThrowIfNullOrEmpty(operation);
        ArgumentNullException.ThrowIfNull(answer);

        lock (_gate) { _scripts[(slot, operation)] = answer; }
        return this;
    }

    public TContract As<TContract>(TestOS os, string slot) where TContract : class
    {
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrEmpty(slot);
        return NeuronProxy.Create<TContract>(new NeuronId(os.Options.DefaultBrain, "world", slot), new WorldSink<TContract>(this, slot));
    }

    internal WorldAnswer Step(string slot, string operation, JsonElement arguments)
    {
        lock (_gate)
        {
            _calls.Add(new WorldCall(slot, operation, arguments));
            if (_scripts.TryGetValue((slot, operation), out var script)) { return script(arguments); }
        }
        throw new InvalidOperationException($"the world has no answer for {slot}.{operation}");
    }

    private sealed class WorldSink<TContract>(World world, string slot) : IInvocationSink where TContract : class
    {
        public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        {
            var arguments = EncodeArguments(call.Method, call.Arguments);
            WorldAnswer answer;
            try { answer = world.Step(slot, call.Method, arguments); }
            catch (Exception error) { return Task.FromException<JsonElement?>(error); }

            return answer switch
            {
                WorldAnswer.Ok ok => Task.FromResult<JsonElement?>(ok.Result),
                WorldAnswer.Fail fail => Task.FromException<JsonElement?>(fail.Error),
                _ => Task.FromException<JsonElement?>(new InvalidOperationException($"Unsupported world answer {answer.GetType().Name}.")),
            };
        }

        public Task Post(NeuronId target, RuntimeInvocation call)
            => throw new NotSupportedException($"{typeof(TContract).Name}.{call.Method} must return Task<T>.");

        public IAsyncEnumerable<JsonElement> Stream(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => throw new NotSupportedException($"{typeof(TContract).Name}.{call.Method} must return Task<T>.");

        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "World<TContract> is a TestOS simulation helper used on JIT test hosts.")]
        private static JsonElement EncodeArguments(string methodName, JsonElement[] args)
        {
            var method = typeof(TContract).GetMethods()
                .FirstOrDefault(m => string.Equals(m.Name, methodName, StringComparison.Ordinal)
                    && m.GetParameters().Count(p => p.ParameterType != typeof(CancellationToken)) == args.Length)
                ?? throw new MissingMethodException(typeof(TContract).Name, methodName);
            var parameters = method.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken)).ToArray();

            var buffer = new ArrayBufferWriter<byte>(256);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                for (var i = 0; i < parameters.Length; i++)
                {
                    if (parameters[i].Name is not { } name) { continue; }
                    writer.WritePropertyName(name);
                    args[i].WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }
    }
}

public abstract record WorldAnswer
{
    public sealed record Ok(JsonElement Result) : WorldAnswer;

    public sealed record Fail(Exception Error) : WorldAnswer;

    public static WorldAnswer Json(string json) => new Ok(JsonElement.Parse(json));

    public static WorldAnswer Text(string text) => new Ok(RuntimeProtocol.SerializeToElement(text, typeof(string)));

    public static WorldAnswer Status(int status) =>
        new Fail(new HttpRequestException($"Response status code does not indicate success: {status}.", null, (HttpStatusCode)status));

    public static WorldAnswer TimedOut() => new Fail(new TaskCanceledException("The request timed out."));
}

public sealed record WorldCall(string Slot, string Operation, JsonElement Arguments);
