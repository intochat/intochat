using System.Text;
using DigitalBrain.Plasticity;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Silo;
using Xunit;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed record TaskSubmitted(string Text) : Signal, ITextSignal;

public sealed record TaskCompleted(string Summary) : Signal;

public sealed class FrameworkEndToEndFacts
{
    [Fact]
    public async Task EndToEndWaveWithInformationStorePlasticityAndVetoGuard()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = new SiloConformanceFixture();
        var host = fixture.CreateHost("e2e-brain");

        var workerId = new NeuronId(host.Brain.Id, new NeuronType("worker"), new NeuronKey("main"));
        var worker = new DelegateNeuron(workerId, env => [new TaskCompleted($"done:{((TaskSubmitted)env.Payload).Text}")]);
        var plasticId = new SynapseId("e2e:route");

        await host.Brain.MountAsync(worker, ct);
        await host.Brain.ConnectAsync(new PlasticWeightedSynapse(plasticId, NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(workerId), 0.6f, SignalSpecifications.OfType<TaskSubmitted>()), ct);
        await host.Brain.ConnectAsync(new VetoSynapse(new SynapseId("e2e:veto"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(workerId), SignalSpecifications.TextContains("forbidden"), "forbidden-input", AuthorityRing.Kernel), ct);

        var blobCid = await host.Brain.Information.PutAsync(Encoding.UTF8.GetBytes("e2e-blob"), ct);
        var okWave = await host.StimulateAndRecordAsync(new TaskSubmitted("build"), new StimulusOptions(Information: new(blobCid, 0, 8)), ct);
        var done = WaveAssertions.AssertFired<TaskCompleted>(okWave);
        Assert.Equal("done:build", done.Summary);

        await host.Brain.FeedbackAsync(okWave[0].TraceId, OutcomeValence.Positive, ct);
        WaveAssertions.AssertDeltaStrengthened(host.Brain, plasticId);

        var blockedWave = await host.StimulateAndRecordAsync(new TaskSubmitted("forbidden"), ct: ct);
        _ = WaveAssertions.AssertVetoed(blockedWave, workerId);
    }
}
