using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Tests.Integration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.TestingHost;

[assembly: AssemblyFixture(typeof(OrleansClusterFixture))]

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed record IntegrationAskSignal(string Text) : Signal;
public sealed record IntegrationMidSignal(string Text) : Signal;
public sealed record IntegrationReplySignal(string Text) : Signal;
public sealed record IntegrationNoteSignal(string Text) : Signal;

public sealed record IntegrationBlockSynapse(
    SynapseId Id,
    NeuronTarget Source,
    NeuronTarget Target,
    string SignalType) : IResonanceSynapse
{
    public ResonanceSynapseEffect Evaluate(in ResonanceSynapseContext context)
        => string.Equals(SignalName.Of(context.Impulse.Signal), SignalType, StringComparison.Ordinal)
            ? ResonanceSynapseEffect.Block
            : ResonanceSynapseEffect.None;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(IntegrationAskSignal))]
[JsonSerializable(typeof(IntegrationMidSignal))]
[JsonSerializable(typeof(IntegrationReplySignal))]
[JsonSerializable(typeof(IntegrationNoteSignal))]
[JsonSerializable(typeof(IntegrationBlockSynapse))]
public sealed partial class IntegrationTestSignalJsonContext : JsonSerializerContext;

public sealed class DigitalBrainTestSiloConfigurator : ISiloConfigurator
{
    public void Configure(ISiloBuilder siloBuilder)
    {
        _ = siloBuilder
            .UseDigitalBrainOrleans(
                configureBrain: static options => options with { DefaultThreshold = 0.35f },
                configureRegistry: static registry =>
                {
                    _ = registry
                        .AddResolver(IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationAskSignal>()
                        .RegisterSignal<IntegrationMidSignal>()
                        .RegisterSignal<IntegrationReplySignal>()
                        .RegisterSignal<IntegrationNoteSignal>()
                        .RegisterSynapse<IntegrationBlockSynapse>();
                })
            .AddDigitalBrainNeuron("counted", static (sp, id) =>
            {
                var counter = sp.GetRequiredService<FactoryConstructionCounter>();
                counter.Increment(id);
                return new CountedFactoryNeuron(id, counter.IncrementDeactivation);
            })
            .ConfigureServices(static services => services.AddSingleton<FactoryConstructionCounter>());
    }
}

public sealed class FactoryConstructionCounter
{
    private readonly ConcurrentDictionary<NeuronId, int> _counts = new();
    private readonly ConcurrentDictionary<NeuronId, int> _deactivations = new();

    public void Increment(NeuronId id) => _ = _counts.AddOrUpdate(id, 1, static (_, c) => c + 1);
    public void IncrementDeactivation(NeuronId id) => _ = _deactivations.AddOrUpdate(id, 1, static (_, c) => c + 1);
    public int GetCount(NeuronId id) => _counts.GetValueOrDefault(id);
    public int GetDeactivationCount(NeuronId id) => _deactivations.GetValueOrDefault(id);
}

public sealed class CountedFactoryNeuron(NeuronId id, Action<NeuronId>? onDeactivated = null) : INeuron
{
    public NeuronId Id => id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        for (var i = 0; i < signals.Length; i++)
        {
            yield return new IntegrationReplySignal($"counted:{((IntegrationAskSignal)signals.Span[i]).Text}");
        }
    }

    public ValueTask OnDeactivatedAsync(CancellationToken ct = default)
    {
        onDeactivated?.Invoke(Id);
        return ValueTask.CompletedTask;
    }
}

public sealed class OrleansClusterFixture : IAsyncLifetime
{
    public TestCluster Cluster { get; private set; } = null!;

    public IServiceProvider SiloServices => ((InProcessSiloHandle)Cluster.Primary!).SiloHost.Services;

    public async ValueTask InitializeAsync()
    {
        var builder = new TestClusterBuilder(1);
        _ = builder.AddSiloBuilderConfigurator<DigitalBrainTestSiloConfigurator>();
        Cluster = builder.Build();
        await Cluster.DeployAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Cluster is not null)
        {
            await Cluster.StopAllSilosAsync();
            await Cluster.DisposeAsync();
        }
    }
}
