using System.Reflection;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Behaviors;

public sealed class BehaviorAuthoringContractFacts
{
    [Fact]
    public void ReactiveSignalsAndAuthoringContractsCarryTheirWireContracts()
    {
        Assert.Equal("behaviors.social.post", typeof(SocialPostReceived).GetCustomAttribute<SignalAttribute>(false)!.Alias);
        Assert.Equal("behaviors.agent.routed", typeof(AgentRequestRouted).GetCustomAttribute<SignalAttribute>(false)!.Alias);

        var post = new SocialPostReceived("x", "elonmusk", "post-1", "Starship flight 9", DateTimeOffset.UtcNow);
        Assert.Equal(post, RoundTrip(post));

        var proposal = new BehaviorScriptProposal(
            "elon-x-tracker",
            "Elon X Tracker",
            "Appends a point to Musk Activity chart on each post.",
            "On SocialPostReceived(author == 'elonmusk')",
            "Brain.On<SocialPostReceived>(...);",
            ConversationKey: "conv-1");
        var back = RoundTrip(proposal);
        Assert.Equal(proposal, back);
        Assert.Equal("conv-1", back.ConversationKey);

        Assert.Equal("brain-1/main", IBehaviorAuthoring.Key("brain-1"));
    }

    private static T RoundTrip<T>(T value)
        where T : class
        => Assert.IsType<T>(RuntimeProtocol.Deserialize(RuntimeProtocol.SerializeToUtf8Bytes(value, typeof(T)), typeof(T)));
}
