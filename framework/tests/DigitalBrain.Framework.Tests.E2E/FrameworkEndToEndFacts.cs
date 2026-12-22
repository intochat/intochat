using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed record TaskSubmitted(string Text) : Signal;

public sealed record TaskCompleted(string Summary) : Signal;

public sealed record ForbiddenTextVetoSynapse(
    string Id,
    NeuronTarget Source,
    NeuronTarget Target,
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
        await using var host = TestBrainHost.Create("e2e-brain");

        var workerId = new NeuronId(host.Brain.Id, "worker", "main");
        var worker = new DelegateNeuron(workerId, env => [new TaskCompleted($"done:{((TaskSubmitted)env.Payload).Text}")]);
        const string plasticId = "e2e:route";

        await host.Brain.MountAsync(worker, ct);
        await host.Brain.ConnectAsync(new Synapse(plasticId, NeuronTarget.All, NeuronTarget.Of(workerId), 0.6f, canLearn: true, signalType: SignalTypes.Of<TaskSubmitted>()), ct);
        await host.Brain.ConnectAsync(new ForbiddenTextVetoSynapse("e2e:veto", NeuronTarget.All, NeuronTarget.Of(workerId), "forbidden"), ct);

        var okWave = await host.StimulateAndRecordAsync(new TaskSubmitted("build"), ct: ct);
        var done = okWave.AssertFired<TaskCompleted>();
        Assert.Equal("done:build", done.Summary);

        await host.Brain.LearnAsync(okWave[0].TraceId, 1f, ct);
        await host.Brain.AssertLearnedDeltaPositiveAsync(plasticId, ct);

        var blockedWave = await host.StimulateAndRecordAsync(new TaskSubmitted("forbidden"), ct: ct);
        Assert.Equal(1, worker.ActivationCount);
        Assert.DoesNotContain(blockedWave, static e => e.Payload is TaskCompleted);
    }
}
