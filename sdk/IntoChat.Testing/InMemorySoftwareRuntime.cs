using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Testing;

public sealed class InMemorySoftwareRuntime : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private InMemorySoftwareRuntime(
        ServiceProvider services,
        InMemoryNeuronRuntime runtime,
        IInvocationSink sink)
    {
        _services = services;
        Runtime = runtime;
        Sink = sink;
    }

    public IServiceProvider Services => _services;
    public InMemoryNeuronRuntime Runtime { get; }
    public IInvocationSink Sink { get; }

    public static InMemorySoftwareRuntime Build<TSoftware>(
        RecordingSignalStream signalStream,
        FakeCallerContext callerContext,
        FakeSecretStore secretStore,
        Action<IServiceCollection>? configureFakes = null)
        where TSoftware : ISoftware
    {
        var runtime = new InMemoryNeuronRuntime();
        var descriptor = TSoftware.Descriptor;

        var services = new ServiceCollection();
        _ = services.AddLogging()
            .AddSingleton<ISignalStream>(signalStream)
            .AddSingleton<IGrainSignalSink>(new RecordingGrainSignalSink(signalStream))
            .AddSingleton<ICallerAmbient>(TestCallerScope.Instance)
            .AddSingleton(callerContext)
            .AddSingleton(secretStore)
            .AddSingleton(runtime)
            .AddSingleton<IInvocationSink>(static _ => new NoOpInvocationSink());

        if (descriptor.ConfigureServicesAction is { } configure)
        {
            configure(services, new ConfigurationBuilder().Build());
        }

        configureFakes?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return new InMemorySoftwareRuntime(provider, runtime, provider.GetRequiredService<IInvocationSink>());
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private sealed class RecordingGrainSignalSink(RecordingSignalStream stream) : IGrainSignalSink
    {
        public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
            => stream.PublishAsync(source.Brain, new Impulse<Signal>(CauseId.New(), source, signal), ct).AsTask();
    }

    private sealed class NoOpInvocationSink : IInvocationSink
    {
        public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
            => throw new NotSupportedException($"No invocation handler registered for '{target}' ({call.Contract}.{call.Method}).");

        public Task Post(NeuronId target, RuntimeInvocation call)
            => throw new NotSupportedException($"No invocation handler registered for '{target}' ({call.Contract}.{call.Method}).");

        public async IAsyncEnumerable<JsonElement> Stream(
            NeuronId target,
            RuntimeInvocation call,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            throw new NotSupportedException($"No stream handler registered for '{target}' ({call.Contract}.{call.Method}).");
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
    }
}
