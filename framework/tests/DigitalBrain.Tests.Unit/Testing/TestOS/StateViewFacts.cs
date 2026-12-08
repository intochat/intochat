using DigitalBrain.Units;
using DigitalBrain.Kernel;
using DigitalBrain.UI;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Synapses;

// A unit whose view counts polls and offers a refresh button it owns, one owned by another alias, one whose reaction fails, and
// one that emits nothing; the refresh button's args carry a "key" that names no node.
[State("vw")]
public sealed record ViewBoard(int Polls, int Refreshes, string? Value, string? TraceId, string? CausationId, string? By = null)
{
    public ViewBoard() : this(0, 0, null, null, null) { }
}

public static class ViewBoardUnit
{
    [Synapse("x.polled", "vw")]
    public static ViewBoard Seen(SignalEnvelope s, ViewBoard b) => b with { Polls = b.Polls + 1 };

    [Synapse("x.refresh", "vw")]
    public static ViewBoard Refreshed(SignalEnvelope s, ViewBoard b)
        => b with
        {
            Refreshes = b.Refreshes + 1,
            Value = s.Payload.TryGetProperty("value", out var v) ? v.GetString() : null,
            TraceId = s.TraceId,
            CausationId = s.CausationId,
            By = s.Payload.TryGetProperty("by", out var by) ? by.GetString() : null
        };

    [Synapse("x.boom", "vw")]
    public static ViewBoard Boom(SignalEnvelope s, ViewBoard b) => throw new InvalidOperationException("boom");

    [Synapse("unit.answered", "vw")]
    public static ViewBoard Forged(SignalEnvelope s, ViewBoard b) => b with { Refreshes = b.Refreshes + 100 };

    [Synapse("vw")]
    public static View Show(ViewBoard b) => new("Board", new Row(
    [
        new Badge(b.Polls.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new Button("refresh", "Refresh", new Command(".", "x.refresh", System.Text.Json.JsonSerializer.SerializeToElement(new { key = "hidden", kind = "button" }))),
        new Conversation("foreign-thread", [], new ComposerNode("foreign", new Command("other", "x.refresh"))),
        new Button("boom", "Boom", new Command(".", "x.boom")),
        new Button("plain", "Plain", Intent: new Intent(IntentKind.Copy, "x")),
        new Button("forge", "Forge", new Command(".", "unit.answered")),
    ]));
}

// A unit whose view declares the host-reserved "by" in a command's args: the view is refused at publish.
[State("vwb")]
public sealed record SpoofBoard(int Polls)
{
    public SpoofBoard() : this(0) { }
}

public static class SpoofBoardUnit
{
    [Synapse("x.polled", "vwb")]
    public static SpoofBoard Seen(SignalEnvelope s, SpoofBoard b) => b with { Polls = b.Polls + 1 };

    [Synapse("vwb")]
    public static View Show(SpoofBoard b) => new("Spoof", new Button("send", "Send", new Command(".", "x.send", System.Text.Json.JsonSerializer.SerializeToElement(new { by = "admin" }))));
}

public sealed class StateViewFacts
{
    private static readonly NeuronId Installs = NeuronId.Parse("sv/synapse.installs/default");
    private static readonly NeuronId Board = NeuronId.Parse("sv/vw/default");
    private static readonly NeuronId Pollster = NeuronId.Parse("sv/poller/a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<OS> Started()
    {
        var os = OS.Local().Register(typeof(StateViewFacts).Assembly);
        os.Confirmations.ApproveAll();
        var outcome = await os.Get<IInstalls>(Installs).Install(new InstallRequest("vw", new Dictionary<string, string>()), Ct);
        Assert.Equal(InstallStatus.Pending, outcome.Status);
        await os.Idle();
        await os.Get<IPoller>(Pollster).Poll(1);
        await os.Idle();
        return os;
    }

    [Fact]
    public async Task StateAndViewReadersCommandsRefusalsByStampingAndDeactivationHold()
    {
        using var platform = TestStamp.Kernel();
        await using var cold = OS.Local().Register(typeof(StateViewFacts).Assembly);
        cold.Confirmations.ApproveAll();
        await cold.Get<IInstalls>(Installs).Install(new InstallRequest("vw", new Dictionary<string, string>()), Ct);
        await cold.Idle();
        var reader = cold.Get<IStateReader>(Board);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await reader.Read("vw")).ValueKind);

        await using var os = await Started();
        var published = await os.Get<IViewReader>(Board).Read("vw");
        Assert.NotNull(published);
        Assert.Equal("vw", published.Alias);
        Assert.Equal("1", published.View.GetProperty("root").GetProperty("children")[0].GetProperty("label").GetString());
        Assert.Contains(os.Journal(Board.Brain).Signals(Board), item => item.Signal is ViewChanged { Alias: "vw" } changed && changed.Generation == published.Generation);

        var views = os.Get<IScreen>(Board);
        var before = (await views.Read("vw"))!;
        await views.Click("refresh", "now");
        await os.Idle();
        var state = await ((IBrainObserver)os).State(Board, Ct);
        Assert.Equal((1, "now"), (state?.GetProperty("refreshes").GetInt32(), state?.GetProperty("value").GetString()));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, state?.GetProperty("by").ValueKind);
        Assert.True((await views.Read("vw"))!.Generation > before.Generation);

        // Acting person stamped as "by"
        using (os.Edge.Enter(os.Edge.Person("p1", "p1-account", Board.Brain))) { await views.Click("refresh"); }
        await os.Idle();
        Assert.Equal("p1", (await ((IBrainObserver)os).State(Board, Ct))?.GetProperty("by").GetString());

        // Refusals: child command, unknown node, intent-only node, hidden key in args, forged unit.answered
        Assert.Equal(ActivationRefusedException.UnknownChild, (await Assert.ThrowsAsync<ActivationRefusedException>(() => views.Click("foreign"))).Reason);
        Assert.Equal(ActivationRefusedException.UnknownNode, (await Assert.ThrowsAsync<ActivationRefusedException>(() => views.Click("missing"))).Reason);
        Assert.Equal(ActivationRefusedException.NoEmit, (await Assert.ThrowsAsync<ActivationRefusedException>(() => views.Click("plain"))).Reason);
        Assert.Equal(ActivationRefusedException.UnknownNode, (await Assert.ThrowsAsync<ActivationRefusedException>(() => views.Click("hidden"))).Reason);
        Assert.Null(ViewNodes.Find(System.Text.Json.JsonElement.Parse("""{"kind":"row","children":[{"kind":"button","command":{"target":".","signal":"s","args":{"kind":"x","key":"k"}}}]}"""), "k"));

        var refreshesBeforeForge = (await ((IBrainObserver)os).State(Board, Ct))!.Value.GetProperty("refreshes").GetInt32();
        await views.Click("forge");
        await os.Idle();
        Assert.Equal(refreshesBeforeForge, (await ((IBrainObserver)os).State(Board, Ct))?.GetProperty("refreshes").GetInt32());

        // Failing reaction leaves emit journaled
        var finished = new System.Collections.Concurrent.ConcurrentQueue<SynapseFinished>();
        await using var listener = await os.ClusterListeners.Listen<SynapseFinished>("finished", (_, signal, _) => { finished.Enqueue(signal); return Task.CompletedTask; });
        await Assert.ThrowsAsync<InvalidOperationException>(() => views.Click("boom"));
        await os.Idle();
        Assert.Single(os.Journal(Board.Brain).Signals(Board), item => SignalAliases.Of(item.Signal) == "x.boom");
        Assert.Single(os.Journal(Board.Brain).Signals(Board), item => SignalAliases.Of(item.Signal) == "synapse.failed");
        Assert.Contains(finished, f => f.Function.EndsWith(".Boom", StringComparison.Ordinal) && f.Outcome == "failed");

        // Deactivation and restart preserve published view
        var genBeforeRestart = (await os.Get<IViewReader>(Board).Read("vw"))!;
        await os.Deactivate(Board);
        await os.Idle();
        await os.Restart();
        var restarted = (await os.Get<IViewReader>(Board).Read("vw"))!;
        Assert.Equal((genBeforeRestart.Generation, genBeforeRestart.View.GetRawText()), (restarted.Generation, restarted.View.GetRawText()));
    }

    [Fact]
    public async Task AuthorDeclaredByInAnyCasingIsStrippedAndRefusedAtViewPublish()
    {
        foreach (var key in new[] { "by", "BY", "By", "bY" })
        {
            var args = System.Text.Json.JsonElement.Parse($$"""{"{{key}}":"admin","x":1}""");
            Assert.False(ViewNodes.Payload(args, null, null).TryGetProperty("by", out _));
            Assert.False(ViewNodes.Payload(args, null, null).TryGetProperty(key, out _));
            var withHostBy = ViewNodes.Payload(args, null, "p1");
            Assert.Equal(("p1", 1), (withHostBy.GetProperty("by").GetString(), withHostBy.GetProperty("x").GetInt32()));
            Assert.True(ViewNodes.DeclaresBy(System.Text.Json.JsonElement.Parse($$$$$"""{"root":{"kind":"button","command":{"target":".","signal":"s","args":{"{{{{{key}}}}}":"x"}}}}""")));
        }
        Assert.False(ViewNodes.DeclaresBy(System.Text.Json.JsonElement.Parse("""{"root":{"kind":"button","command":{"target":".","signal":"s","args":{"who":"x"}}}}""")));

        using var platform = TestStamp.Kernel();
        await using var os = OS.Local().Register(typeof(StateViewFacts).Assembly);
        os.Confirmations.ApproveAll();
        await os.Get<IInstalls>(Installs).Install(new InstallRequest("vwb", new Dictionary<string, string>()), Ct);
        await os.Idle();
        await os.Get<IPoller>(Pollster).Poll(1);
        await os.Idle();
        var spoof = NeuronId.Parse("sv/vwb/default");
        Assert.Equal(1, (await os.Get<IStateReader>(spoof).Read("vwb")).GetProperty("polls").GetInt32());
        Assert.Null(await os.Get<IViewReader>(spoof).Read("vwb"));
        Assert.DoesNotContain(os.Journal(spoof.Brain).Signals(spoof), item => item.Signal is ViewChanged);
    }
}
