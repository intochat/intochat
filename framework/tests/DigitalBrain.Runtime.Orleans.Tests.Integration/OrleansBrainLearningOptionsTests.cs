using System.Runtime.CompilerServices;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration;

public sealed class OrleansBrainLearningOptionsTests(OrleansClusterFixture fixture) : IClassFixture<OrleansClusterFixture>
{
    private OrleansBrainFactory Factory => fixture.SiloServices.GetRequiredService<OrleansBrainFactory>();

    [Fact]
    public async Task LearnAsync_PositiveAndNegativeOutcomesAdjustPlasticSynapseWeight()
    {
        var ct = TestContext.Current.CancellationToken;
        var positiveDelta = await RunSingleLearningStepAsync(Outcome.Success, ct);
        var negativeDelta = await RunSingleLearningStepAsync(Outcome.Failure, ct);

        Assert.True(positiveDelta > 0f, $"Expected positive PersonalDelta, got {positiveDelta}.");
        Assert.True(negativeDelta < 0f, $"Expected negative PersonalDelta, got {negativeDelta}.");
    }

    private async Task<float> RunSingleLearningStepAsync(Outcome outcome, CancellationToken ct)
    {
        var brainId = new BrainId($"brain-learn-opt-{Guid.NewGuid():N}");
        await using var brain = Factory.CreateBrain(brainId);
        var neuronId = new NeuronId(brainId, "motor", "m1");
        var synapseId = new SynapseId("syn-1");

        await brain.MountAsync(new EchoNeuron(neuronId), ct);
        await brain.ConnectAsync(
            WeightedSynapse.For<IntegrationAskSignal>(synapseId, NeuronTarget.All, neuronId, 0.5f, isPlastic: true),
            ct);

        var cause = await brain.SendAsync(new IntegrationAskSignal("go"), ct);
        await brain.LearnAsync(cause, outcome, ct);

        var synapse = Assert.IsType<WeightedSynapse>(Assert.Single(await brain.GetSynapsesAsync(ct), s => s.Id == synapseId));
        return synapse.PersonalDelta;
    }

    private sealed class EchoNeuron(NeuronId id) : INeuron
    {
        public NeuronId Id => id;

        public async IAsyncEnumerable<Signal> ProcessAsync(
            ReadOnlyMemory<Signal> signals,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            for (var i = 0; i < signals.Length; i++)
            {
                yield return new IntegrationReplySignal(((IntegrationAskSignal)signals.Span[i]).Text);
            }
        }
    }
}
