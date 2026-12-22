using DigitalBrain;
using IntoChat.Invocation;
using IntoChat.Modules.AI;
using IntoChat.Modules.Apps.Swarm;
using IntoChat.Testing;
using IntoChat.UI;

namespace IntoChat.Tests.Unit.Apps.Swarm;

public sealed class SwarmScreenFacts
{
    private static readonly BrainId OwnerBrain = new("owner-swarm-screen");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwarmScreen_RendersAllFourTabs_WithOrchestrationsTasksAndGraph()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        os.Register<OrchestratorNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var id = OrchestrationId.From("swarm", "root-1").Value;
        var orch = os.Get<IOrchestrator>(new NeuronId(OwnerBrain, "ai.orchestrator", id));
        await orch.Start(
            "swarm",
            "root-1",
            "Ship Swarm UI",
            "conversations/main",
            [
                new OrchestrationTaskSpec("t1", "Build Screen", "worker", OwnedPaths: ["src/Modules/Workspace"]),
                new OrchestrationTaskSpec("t2", "Verify Screen", "verifier", DependsOn: ["t1"]),
            ],
            ct: Ct);

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", "default"));
        var overview = await screen.Open();
        Assert.NotNull(overview);
        Assert.Contains("Ship Swarm UI", System.Text.Json.JsonSerializer.Serialize(overview), StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("orchestrations"), typeof(SwarmSelectTab))));
        var orchJson = System.Text.Json.JsonSerializer.Serialize(await screen.Read());
        Assert.Contains("Ship Swarm UI", orchJson, StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("tasks"), typeof(SwarmSelectTab))));
        var tasksJson = System.Text.Json.JsonSerializer.Serialize(await screen.Read());
        Assert.Contains("Build Screen", tasksJson, StringComparison.Ordinal);

        await screen.Dispatch(new Command(".", "swarm.ui.select-tab", RuntimeProtocol.SerializeToElement(new SwarmSelectTab("graph"), typeof(SwarmSelectTab))));
        var graphJson = System.Text.Json.JsonSerializer.Serialize(await screen.Read());
        Assert.Contains("t1 to t2", graphJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwarmScreen_WhenIdle_ShowsCalmEmptyState()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        os.Register<OrchestratorNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", "default"));
        var idleJson = System.Text.Json.JsonSerializer.Serialize(await screen.Open());

        Assert.Contains("Idle", idleJson, StringComparison.Ordinal);
        Assert.Contains("No active orchestrations", idleJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwarmScreen_WithActiveOrchestration_ShowsLiveInOverview()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        os.Register<OrchestratorNeuron>();
        os.Register<SwarmScreenNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var id = OrchestrationId.From("ino", "turn-1").Value;
        var orch = os.Get<IOrchestrator>(new NeuronId(OwnerBrain, "ai.orchestrator", id));
        await orch.Start("ino", "turn-1", "Draft weekly summary", "conversations/main", ct: Ct);

        var screen = os.Get<IScreen>(new NeuronId(OwnerBrain, "app.swarm", "default"));
        var overviewJson = System.Text.Json.JsonSerializer.Serialize(await screen.Open());

        Assert.Contains("Live", overviewJson, StringComparison.Ordinal);
        Assert.Contains("Draft weekly summary", overviewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("No active orchestrations", overviewJson, StringComparison.Ordinal);
    }
}
