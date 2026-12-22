using DigitalBrain.Engine;
using DigitalBrain.Engine.Synapses;
using DigitalBrain.Engine.Thinking;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed class FrameworkEndToEndFacts
{
    private sealed record QueryVectorSignal(string Text, ReadOnlyMemory<float> Vector384) : Signal, IVectorSignal;
    private sealed record IntentClassifiedSignal(string Intent) : Signal;
    private sealed record FinalAnswerSignal(string Answer) : Signal;

    [Fact]
    public async Task EndToEndCompositeBrainRoutesViaVennAndResonanceObservesStreamAndLearns()
    {
        var ct = TestContext.Current.CancellationToken;
        var venn = new VennVdmBrainEngine();
        await using var host = TestBrainHost.Create("e2e-brain", engine: new CompositeBrainEngine([venn, new HebbianPlasticityEngine()]));

        var classifier = new DelegateNeuron(new NeuronId(host.Brain.Id, "classifier", "alpha"), static s => s is QueryVectorSignal q ? [new IntentClassifiedSignal(q.Text)] : []);
        var responder = new DelegateNeuron(new NeuronId(host.Brain.Id, "responder", "alpha"), static s => s is IntentClassifiedSignal c ? [new FinalAnswerSignal($"ok:{c.Intent}")] : []);
        await host.Brain.MountAsync(classifier, ct);
        await host.Brain.MountAsync(responder, ct);

        var head = CompileIntentHead(NeuronTarget.Of(classifier.Id), NeuronTarget.Of(responder.Id));
        await host.Brain.ConnectAsync(head, ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("e2e:c->r"), NeuronTarget.Of(classifier.Id), NeuronTarget.Of(responder.Id), 0.85f, isPlastic: true), ct);

        using var subCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var observedTask = ObserveFirstAsync(host.Brain.On<FinalAnswerSignal>(responder, subCts.Token));
        var reply = await host.Brain.AskAsync<FinalAnswerSignal>(new QueryVectorSignal("hello", MakeUnitVector(0)), ct);
        var observed = await observedTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
        subCts.Cancel();

        Assert.Equal("ok:hello", reply.Signal.Answer);
        Assert.Equal(reply.Signal, observed.Signal);
        await host.Brain.LearnAsync(reply.Cause, Outcome.Success, ct);
        await host.Brain.AssertPersonalDeltaPositiveAsync(new SynapseId("e2e:c->r"), ct);
        Assert.NotEmpty(venn.GetPrecedents(head.Id));
    }

    private static VennSynapse CompileIntentHead(NeuronTarget a, NeuronTarget b)
    {
        var cases = new List<VennTrainingCase>(24);
        for (var i = 0; i < 12; i++)
        {
            cases.Add(new VennTrainingCase(a, MakeUnitVector(0), 1f));
            cases.Add(new VennTrainingCase(b, MakeUnitVector(1), 1f));
        }

        return VennVdmBrainEngine.CompileHead(new SynapseId("e2e:venn"), NeuronTarget.All, VennHeadKind.CosineAbstention, cases, abstentionThreshold: 0.5f);
    }

    private static float[] MakeUnitVector(int index)
    {
        var v = new float[VennSynapse.Dimensions];
        v[index] = 1f;
        return v;
    }

    private static async Task<Impulse<FinalAnswerSignal>> ObserveFirstAsync(IAsyncEnumerable<Impulse<FinalAnswerSignal>> stream)
    {
        await foreach (var item in stream)
        {
            return item;
        }

        throw new InvalidOperationException("Stream ended without emitting.");
    }
}
