using IntoChat.OS.Apps.CustomerResearcher;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.UI;
using IntoChat.Muncly.Screens;

namespace IntoChat.OS.Apps.Tests.Unit;

// Every redesigned app proves its state & invariants: no reachable state breaks an [Invariant] or draws two controls with one key.
public sealed class StateAndInvariantsFacts
{
    [Fact]
    public void TasksHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<TasksWorkspaceState>.ExploreScreen<TasksApp>(maxStates: 32).EnsureHealthy().IsHealthy);

    [Fact]
    public void CustomerResearcherHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<CustomerResearcherState>.ExploreScreen<CustomerResearcherApp>(maxStates: 32).EnsureHealthy().IsHealthy);

    [Fact]
    public void MunclyHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<MunclyAppState>.ExploreScreen<MunclyApp>(
            new ChoiceSet().ForType(new BrowserNavArgs(BaseUrl: MunclyAppState.DefaultBaseUrl)),
            maxStates: 32).EnsureHealthy().IsHealthy);
}
