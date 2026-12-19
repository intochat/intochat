using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Swarm;
using IntoChat.OS.Modules.Workspace.Apps.Swarm;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Apps.Swarm;

public sealed class SwarmScreenFacts
{
    private static readonly BrainId OwnerBrain = new("owner-swarm-screen");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwarmScreen_RendersAllFourTabs_AndDeterministicallyReplaysGraphBySeq()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<WorkNeuron>();
        os.Register<SwarmBoardNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var work = os.Get<IWork>(new NeuronId(OwnerBrain, "ai.work", IWork.DefaultKey));
        var root = await work.Begin("swarm", "root-1", "Ship Swarm UI", 2, "conversations/main", Ct);

        var board = os.Get<ISwarmBoard>(new NeuronId(OwnerBrain, "ai.swarm-board", ISwarmBoard.DefaultKey));
        await board.Initialize(new SwarmGoal(root.WorkId, "Ship Swarm UI", "conversations/main"), Ct);
        await board.UpsertMember(new SwarmMember("coordinator", "lead", "neon-low", "working"), Ct);
        await board.UpsertMember(new SwarmMember("worker-a", "worker", "neon-low", "waiting"), Ct);
        await board.Post("coordinator", ["worker-a"], "brief", "Build SwarmScreenNeuron", root.WorkId, Ct);
        await board.Post("worker-a", ["coordinator"], "result", "[done] SwarmScreenNeuron built", root.WorkId, Ct);

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", ISwarmBoard.DefaultKey));
        var overview = await screen.Open();
        Assert.NotNull(overview);
        Assert.Contains("Ship Swarm UI", System.Text.Json.JsonSerializer.Serialize(overview), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("board"), typeof(SwarmSelectTab))));
        var boardView = await screen.Read();
        Assert.Contains("[done] SwarmScreenNeuron built", System.Text.Json.JsonSerializer.Serialize(boardView), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("members"), typeof(SwarmSelectTab))));
        var membersView = await screen.Read();
        Assert.Contains("worker-a", System.Text.Json.JsonSerializer.Serialize(membersView), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("graph"), typeof(SwarmSelectTab))));
        var liveGraphJson = System.Text.Json.JsonSerializer.Serialize(await screen.Read());
        Assert.Contains("worker-a to @coordinator", liveGraphJson, StringComparison.Ordinal);

        // Scrub back to Seq #1: edge #2 (worker-a to @coordinator) must disappear deterministically
        await screen.Dispatch(new Command(".", "swarm.ui.scrub", RuntimeProtocol.SerializeToElement(new SwarmScrubSeq(1), typeof(SwarmScrubSeq))));
        var replayedGraphJson = System.Text.Json.JsonSerializer.Serialize(await screen.Read());
        Assert.Contains("Replay #1", replayedGraphJson, StringComparison.Ordinal);
        Assert.Contains("coordinator to @worker-a", replayedGraphJson, StringComparison.Ordinal);
        Assert.DoesNotContain("worker-a to @coordinator", replayedGraphJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwarmScreen_WhenIdle_ShowsCalmEmptyStateWithoutPlaceholderChrome()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<WorkNeuron>();
        os.Register<SwarmBoardNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", ISwarmBoard.DefaultKey));
        var idleJson = System.Text.Json.JsonSerializer.Serialize(await screen.Open());

        Assert.Contains("Idle", idleJson, StringComparison.Ordinal);
        Assert.Contains("No active swarm runs", idleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Views", idleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Warm Paper pill tabs", idleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Live Activity", idleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("0 / 0", idleJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwarmScreen_WithOnlyActiveWork_ShowsLiveWorkInOverview()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register<WorkNeuron>();
        os.Register<SwarmBoardNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var work = os.Get<IWork>(new NeuronId(OwnerBrain, "ai.work", IWork.DefaultKey));
        await work.Begin("ino", "turn-1", "Draft weekly summary", 3, "conversations/main", Ct);

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", ISwarmBoard.DefaultKey));
        var overviewJson = System.Text.Json.JsonSerializer.Serialize(await screen.Open());

        Assert.Contains("Live", overviewJson, StringComparison.Ordinal);
        Assert.Contains("Draft weekly summary", overviewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("No active swarm runs", overviewJson, StringComparison.Ordinal);
    }
}
