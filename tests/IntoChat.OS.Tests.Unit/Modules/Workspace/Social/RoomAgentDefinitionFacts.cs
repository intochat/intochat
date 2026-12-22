using IntoChat.OS.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Social;

public sealed class RoomAgentDefinitionFacts
{
    [Fact]
    public void SharedRoomAgentPolicyEnforcesStrictPrivateBrainIsolation()
    {
        var definition = SharedRoomAgentPolicy.CreateRoomAgent("Trip Planning");

        Assert.Equal(SharedRoomAgentPolicy.DefaultRoomDisplayName, definition.DisplayName);
        Assert.Empty(definition.Contexts);
        Assert.False(definition.IncludeComponentOperations);
        Assert.Null(definition.ToolSources);
        Assert.Null(definition.MemoryScopeKey);
        Assert.Equal(SenderKind.Agent, SharedRoomAgentPolicy.RoomAgentSender.Kind);

        // The room filter keeps only [RoomSafe] contracts on the caller-derived surface; the room seat reads IConversation.
        Assert.True(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IConversation)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IntoChat.OS.UI.IScreen)));
    }

    [Fact]
    public void ConfineStripsPrivateContextsComponentOperationsToolSourcesAndMemoryScope()
    {
        var privileged = new AgentDefinition
        {
            DisplayName = "Custom Bot",
            Instructions = "Be helpful.",
            Contexts = ["context/profile", "context/private"],
            IncludeComponentOperations = true,
            ToolSources = ["mcp-private"],
            MemoryScopeKey = "memory/bots/custom",
        };

        var confined = SharedRoomAgentPolicy.Confine(privileged, "Shared Room");
        SharedRoomAgentPolicy.AssertConfined(confined);

        Assert.Empty(confined.Contexts);
        Assert.False(confined.IncludeComponentOperations);
        Assert.Null(confined.ToolSources);
        Assert.Null(confined.MemoryScopeKey);
        Assert.Contains("zero access to any participant's private brain", confined.Instructions, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { IncludeComponentOperations = true }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { MemoryScopeKey = "memory/bots/custom" }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { ToolSources = ["mcp-private"] }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { Contexts = ["context/profile"] }));
    }

    [Theory]
    [InlineData("@Ino help us decide", true)]
    [InlineData("hey @ino, what do you think?", true)]
    [InlineData("Can you check (@Ino)?", true)]
    [InlineData("hello everyone", false)]
    [InlineData("email@ino.com", false)]
    [InlineData("piano lesson at 5", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMentionedMatchesOnlyExplicitInoMentions(string? text, bool expected)
    {
        Assert.Equal(expected, SharedRoomAgentPolicy.IsMentioned(text));
    }
}
