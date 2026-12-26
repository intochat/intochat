using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Engine;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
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
            .AddSingleton<IContractBridgeResolver, ServiceProviderContractBridgeResolver>()
            .AddSingleton<IInvocationSink>(static _ => new NoOpInvocationSink())
            .AddSingleton<INeuronProxies>(static sp => new BridgeNeuronProxies(sp, sp.GetRequiredService<IInvocationSink>()));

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

    internal sealed class BridgeNeuronProxies(IServiceProvider services, IInvocationSink? sink) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
            => ContractGrainBridge.TryResolve(services, typeof(T), id, out var bridged) && bridged is T typed
                ? typed
                : sink is not null
                    ? NeuronProxy.Create<T>(id, sink)
                    : throw new InvalidOperationException($"No contract bridge or invocation sink is registered for '{typeof(T).FullName}' ({id}).");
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
