using IntoChat.Apps.Tasks;
using IntoChat.UI;

namespace IntoChat.Apps.Tests.Unit;

public sealed class StateAndInvariantsFacts
{
    [Fact]
    public void TasksHoldsItsInvariantsInEveryReachableState()
        => Assert.True(AggregateExplorer<TasksWorkspaceState>.ExploreScreen<TasksApp>(maxStates: 32).EnsureHealthy().IsHealthy);
}
