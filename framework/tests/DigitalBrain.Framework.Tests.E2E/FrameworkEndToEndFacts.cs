using DigitalBrain.Testing;
using DigitalBrain.Testing.Silo;
using Xunit;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed record TaskSubmitted(string Text) : Signal;

public sealed record TaskCompleted(string Summary) : Signal;

public sealed record ForbiddenTextVetoSynapse(
    SynapseId Id,
    NeuronSelector Source,
    NeuronSelector Target,
    string ForbiddenSubstring) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context)
        => context.Stimulus.Payload is TaskSubmitted submitted
            && submitted.Text.Contains(ForbiddenSubstring, StringComparison.OrdinalIgnoreCase)
            ? SynapseEffect.Block
            : SynapseEffect.None;
}

public sealed class FrameworkEndToEndFacts
{
    [Fact]
    public async Task EndToEndWaveWithPlasticityAndVetoGuard()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = new SiloConformanceFixture();
        var host = fixture.CreateHost("e2e-brain");

        var workerId = new NeuronId(host.Brain.Id, "worker", "main");
        var worker = new DelegateNeuron(workerId, env => [new TaskCompleted($"done:{((TaskSubmitted)env.Payload).Text}")]);
        var plasticId = new SynapseId("e2e:route");

        await host.Brain.MountAsync(worker, ct);
        await host.Brain.ConnectAsync(new Synapse(plasticId, NeuronSelector.Any, NeuronSelector.For(workerId), 0.6f, plastic: true, signalType: SignalTypes.Of<TaskSubmitted>()), ct);
        await host.Brain.ConnectAsync(new ForbiddenTextVetoSynapse(new SynapseId("e2e:veto"), NeuronSelector.Any, NeuronSelector.For(workerId), "forbidden"), ct);

        var okWave = await host.StimulateAndRecordAsync(new TaskSubmitted("build"), ct: ct);
        var done = WaveAssertions.AssertFired<TaskCompleted>(okWave);
        Assert.Equal("done:build", done.Summary);

        await host.Brain.FeedbackAsync(okWave[0].TraceId, 1f, ct);
        WaveAssertions.AssertDeltaStrengthened(host.Brain, plasticId);

        var blockedWave = await host.StimulateAndRecordAsync(new TaskSubmitted("forbidden"), ct: ct);
        Assert.Equal(1, worker.ActivationCount);
        Assert.DoesNotContain(blockedWave, static e => e.Payload is TaskCompleted);
    }
}
