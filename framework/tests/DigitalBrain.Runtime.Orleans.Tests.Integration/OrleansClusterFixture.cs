using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.TestingHost;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed record IntegrationAskSignal(string Text) : Signal;

public sealed record IntegrationMidSignal(string Text) : Signal;

public sealed record IntegrationReplySignal(string Text) : Signal;

public sealed record IntegrationNoteSignal(string Text) : Signal;

public sealed record IntegrationBlockSynapse(
    string Id,
    NeuronTarget Source,
    NeuronTarget Target,
    string SignalType) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context)
        => string.Equals(context.Stimulus.SignalType, SignalType, StringComparison.Ordinal)
            ? SynapseEffect.Block
            : SynapseEffect.None;
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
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
                        .RegisterSignal<IntegrationAskSignal>("test.int.ask@1", IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationMidSignal>("test.int.mid@1", IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationReplySignal>("test.int.reply@1", IntegrationTestSignalJsonContext.Default)
                        .RegisterSignal<IntegrationNoteSignal>("test.int.note@1", IntegrationTestSignalJsonContext.Default)
                        .RegisterSynapse<IntegrationBlockSynapse>("test.int.block@1", IntegrationTestSignalJsonContext.Default);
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

public sealed class CountedFactoryNeuron(NeuronId id, Action<NeuronId>? onDeactivated = null) : NeuronBase(id)
{
    public override async IAsyncEnumerable<Signal> ReactAsync(
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        foreach (var stimulus in stimuli)
        {
            yield return new IntegrationReplySignal($"counted:{((IntegrationAskSignal)stimulus.Payload).Text}");
        }
    }

    public override ValueTask OnDeactivatedAsync(CancellationToken ct = default)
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
