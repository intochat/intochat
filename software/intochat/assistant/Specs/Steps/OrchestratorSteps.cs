using IntoChat.Sdk.Tools.Work;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class OrchestratorSteps(AssistantWorld world)
{
    [When("I spawn an orchestrated run for goal {string}")]
    public async Task WhenSpawnRun(string goal)
    {
        world.ActiveRun = await world.Orchestrator.Spawn(new OrchestrationSpawnRequest(goal, DelegationTiers.Worker));
    }

    [Then("active runs include the spawned run in phase {string}")]
    public async Task ThenActiveRunsInclude(string phase)
    {
        var active = await world.Orchestrator.Active();
        var run = Assert.Single(active, r => r.RunId == world.ActiveRun!.RunId);
        Assert.Equal(phase, run.Phase);
    }

    [When("I steer the spawned run with action {string} and note {string}")]
    public async Task WhenSteerRun(string action, string note)
    {
        world.ActiveRun = await world.Orchestrator.Steer(
            world.ActiveRun!.RunId,
            new OrchestrationSteerRequest(action, note));
    }

    [Then("the spawned run is in phase {string}")]
    public async Task ThenSpawnedRunPhaseIs(string phase)
    {
        var fetched = await world.Orchestrator.Get(world.ActiveRun!.RunId);
        Assert.NotNull(fetched);
        Assert.Equal(phase, fetched.Phase);
    }

    [Then("active runs no longer include the spawned run")]
    public async Task ThenActiveRunsExcludeSpawned()
    {
        var active = await world.Orchestrator.Active();
        Assert.DoesNotContain(active, r => r.RunId == world.ActiveRun!.RunId);
    }
}
