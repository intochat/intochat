using System.Runtime.CompilerServices;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class OrleansBrainLearningOptionsTests(OrleansClusterFixture fixture) : IClassFixture<OrleansClusterFixture>
{
    private OrleansBrainFactory Factory => fixture.SiloServices.GetRequiredService<OrleansBrainFactory>();

    [Fact]
    public async Task CreateBrain_CustomLearningRate_AppliesToLearnAsyncAfterStimulation()
    {
        var ct = TestContext.Current.CancellationToken;
        var defaultDelta = await RunSingleLearningStepAsync(options: null, ct);
        var highRateOptions = BrainOptions.Default with
        {
            Learning = new LearningOptions { Rate = 0.9f, HopDecay = 0.85f, MaxRetainedTraces = 64 },
        };
        var customDelta = await RunSingleLearningStepAsync(highRateOptions, ct);

        Assert.True(
            customDelta > defaultDelta * 2f,
            $"Expected custom Learning.Rate (0.9) delta > 2x default (0.18) delta, got custom={customDelta}, default={defaultDelta}.");
    }

    private async Task<float> RunSingleLearningStepAsync(BrainOptions? options, CancellationToken ct)
    {
        var brainId = new BrainId($"brain-learn-opt-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId, options);
        var neuronId = new NeuronId(brainId, "motor", "m1");
        const string synapseId = "syn-1";
        const string traceId = "trace-1";

        await brain.MountAsync(new EchoNeuron(neuronId), ct);
        await brain.ConnectAsync(
            new Synapse(synapseId, NeuronTarget.All, NeuronTarget.Of(neuronId), 0.5f, canLearn: true, signalType: SignalTypes.Of<IntegrationAskSignal>()),
            ct);

        await foreach (var _ in brain.StimulateAsync(new IntegrationAskSignal("go"), new StimulusOptions(TraceId: traceId, MaxHops: 1), ct)) { }
        await brain.LearnAsync(traceId, 1.0f, ct);

        var synapse = Assert.IsType<Synapse>(Assert.Single(await brain.GetSynapsesAsync(ct), s => s.Id == synapseId));
        return synapse.LearnedDelta;
    }

    private sealed class EchoNeuron(NeuronId id) : NeuronBase(id)
    {
        public override async IAsyncEnumerable<Signal> ReactAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (var stimulus in stimuli)
            {
                yield return new IntegrationReplySignal(((IntegrationAskSignal)stimulus.Payload).Text);
            }
        }
    }
}
