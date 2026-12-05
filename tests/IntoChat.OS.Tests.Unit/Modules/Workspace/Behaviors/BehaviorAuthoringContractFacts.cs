using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Behaviors;

public sealed class BehaviorAuthoringContractFacts
{
    [Fact]
    public void ReactiveSignalsAndAuthoringContractsCarryExpectedPayloads()
    {
        var now = DateTimeOffset.UtcNow;
        var post = new SocialPostReceived("x", "elonmusk", "post-1", "Starship flight 9", now);
        var routed = new AgentRequestRouted("conv-1", "entry-1", "csharp-dev", "Review this PR");
        var proposal = new BehaviorScriptProposal(
            "elon-x-tracker",
            "Elon X Tracker",
            "Appends a point to Musk Activity chart on each post.",
            "On SocialPostReceived(author == 'elonmusk')",
            "Brain.On<SocialPostReceived>(...);");

        Assert.Equal("elonmusk", post.Author);
        Assert.Equal("csharp-dev", routed.TargetHandle);
        Assert.Equal("elon-x-tracker", proposal.ScriptId);
        Assert.Equal("brain-1/main", IBehaviorAuthoring.Key("brain-1"));
    }
}
