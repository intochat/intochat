using IntoChat.Muncly.Screens;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tests.Unit;

public sealed class StateAndInvariantsFacts
{
    [Fact]
    public void TasksHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<TasksWorkspaceState>.ExploreScreen<TasksApp>(maxStates: 32).EnsureHealthy().IsHealthy);

    [Fact]
    public void MunclyHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<MunclyAppState>.ExploreScreen<MunclyApp>(
            new ChoiceSet().ForType(new BrowserNavArgs(BaseUrl: MunclyAppState.DefaultBaseUrl)),
            maxStates: 32).EnsureHealthy().IsHealthy);
}
