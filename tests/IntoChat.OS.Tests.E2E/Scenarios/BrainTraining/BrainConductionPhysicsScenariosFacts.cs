using static IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining.BrainTrainingMcpHarness;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.BrainTraining;

public sealed class BrainConductionPhysicsScenariosFacts
{
    [Fact]
    public async Task T01_MyelinatedPinnedSynapseConductsDeterministicallyOneToOne()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t01");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "pin-e1", "*", null, Echo, "e1", mode: "pin", ct: ct);

        var result = await PropagateAsync(client, brainId, "training", "ch1", "hello-pin", ct: ct);

        var reply = Assert.Single(result.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Equal("ch1", reply.Channel);
        Assert.Equal("echo:hello-pin", reply.Payload);
    }

    [Fact]
    public async Task T02_SubThresholdPlasticSynapseStaysSilentWhileSuperThresholdFires()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t02");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "weak", ct);
        _ = await MountAsync(client, brainId, Echo, "strong", ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-weak", "*", null, Echo, "weak", mode: "plastic", baseWeight: 0.10f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "p-strong", "*", null, Echo, "strong", mode: "plastic", baseWeight: 0.60f, isPlastic: true, ct: ct);

        var result = await PropagateAsync(client, brainId, "training", "ch2", "threshold-check", ct: ct);

        var replies = result.Impulses.Where(static i => i.SignalType == "BrainReplySignal").ToArray();
        var firing = Assert.Single(replies);
        Assert.Contains("strong", firing.Source, StringComparison.Ordinal);
        Assert.DoesNotContain(replies, static r => r.Source.Contains("weak", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T03_DendriticTwoInputSoftAndCoincidenceDetection()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t03");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Relay, "r1", ct);
        _ = await MountAsync(client, brainId, Relay, "r2", ct);
        _ = await MountAsync(client, brainId, Sink, "s1", ct);

        _ = await ConnectSynapseAsync(client, brainId, "in-r1", "*", null, Relay, "r1", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r1-s1", Relay, "r1", Sink, "s1", mode: "plastic", baseWeight: 0.20f, isPlastic: true, ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "r2-s1", Relay, "r2", Sink, "s1", mode: "plastic", baseWeight: 0.20f, isPlastic: true, ct: ct);

        var singleInput = await PropagateAsync(client, brainId, "training", "ch3", "one-relay", ct: ct);
        Assert.DoesNotContain(singleInput.Impulses, static i => i.SignalType == "BrainReplySignal");

        _ = await ConnectSynapseAsync(client, brainId, "in-r2", "*", null, Relay, "r2", mode: "pin", ct: ct);

        var dualInput = await PropagateAsync(client, brainId, "training", "ch3", "two-relays", ct: ct);
        Assert.Contains(dualInput.Impulses, static i => i.SignalType == "BrainReplySignal" && i.Source.Contains("s1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T04_InhibitoryGuardSynapseHardVetoesExcitatoryAndPinnedRoutes()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t04");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e1", ct);
        _ = await ConnectSynapseAsync(client, brainId, "pin-e1", "*", null, Echo, "e1", mode: "pin", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "inh-e1", "*", null, Echo, "e1", mode: "inhibit", baseWeight: 0.90f, ct: ct);

        var vetoed = await PropagateAsync(client, brainId, "training", "ch4", "blocked", ct: ct);
        Assert.DoesNotContain(vetoed.Impulses, static i => i.SignalType == "BrainReplySignal");

        _ = await DisconnectSynapseAsync(client, brainId, "inh-e1", ct);

        var unblocked = await PropagateAsync(client, brainId, "training", "ch4", "allowed", ct: ct);
        var reply = Assert.Single(unblocked.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Equal("echo:allowed", reply.Payload);
    }

    [Fact]
    public async Task T05_PinnedMotorRoutesSurviveHighFanoutWithoutHubDamping()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t05");
        await using var client = await ConnectAsync(ct);

        for (var i = 1; i <= 20; i++)
        {
            var key = $"e{i:D2}";
            _ = await MountAsync(client, brainId, Echo, key, ct);
            _ = await ConnectSynapseAsync(client, brainId, $"pin-{key}", "*", null, Echo, key, mode: "pin", ct: ct);
        }

        var result = await PropagateAsync(client, brainId, "training", "ch5", "fanout", ct: ct);
        var replies = result.Impulses.Where(static i => i.SignalType == "BrainReplySignal").ToArray();
        Assert.True(replies.Length >= 12, $"Expected pinned motor routes to fire without hub damping, got {replies.Length} replies.");
    }

    [Fact]
    public async Task T06_SignalTypeFilteringIsolatesTrainingFromTransformedChannels()
    {
        var ct = TestContext.Current.CancellationToken;
        var brainId = NewBrainId("t06");
        await using var client = await ConnectAsync(ct);

        _ = await MountAsync(client, brainId, Echo, "e-train", ct);
        _ = await MountAsync(client, brainId, Echo, "e-trans", ct);
        _ = await ConnectSynapseAsync(client, brainId, "sig-train", "*", null, Echo, "e-train", mode: "pin", signalType: "training", ct: ct);
        _ = await ConnectSynapseAsync(client, brainId, "sig-trans", "*", null, Echo, "e-trans", mode: "pin", signalType: "transformed", ct: ct);

        var trainRes = await PropagateAsync(client, brainId, "training", "ch6", "alpha", ct: ct);
        var trainReply = Assert.Single(trainRes.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Contains("e-train", trainReply.Source, StringComparison.Ordinal);

        var transRes = await PropagateAsync(client, brainId, "transformed", "ch6", "beta", tag: "v1", ct: ct);
        var transReply = Assert.Single(transRes.Impulses, static i => i.SignalType == "BrainReplySignal");
        Assert.Contains("e-trans", transReply.Source, StringComparison.Ordinal);
    }
}
