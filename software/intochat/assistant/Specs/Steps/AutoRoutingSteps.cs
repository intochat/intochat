using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class AutoRoutingSteps(AssistantWorld world)
{
    [Given("the assistant runtime is running")]
    public Task GivenAssistantRuntimeIsRunning() => world.BootAsync();

    [Given("no AI provider is configured")]
    public void GivenNoAiProviderConfigured() => world.ClientFactory.ThrowNoProvider = true;

    [When("I send a turn {string} in conversation {string}")]
    public async Task WhenSendTurn(string prompt, string conversationId)
    {
        var req = new AgentTurnRequested(
            ConversationId: conversationId,
            UserEntryId: "u-1",
            AgentHandle: "ino",
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null);

        world.LastResult = await world.AskGrain(conversationId).StartTurnAsync(req, []);
    }

    [Then("the turn succeeds with text {string}")]
    public void ThenTurnSucceedsWithText(string expected)
    {
        Assert.NotNull(world.LastResult);
        Assert.True(world.LastResult.Succeeded);
        Assert.Equal(expected, world.LastResult.Text);
    }

    [Then("the resolved model id is {string}")]
    public void ThenResolvedModelIdIs(string modelId)
    {
        Assert.Equal(modelId, world.LastResult?.ModelId);
    }

    [Then("the turn fails with error {string}")]
    public void ThenTurnFailsWithError(string error)
    {
        Assert.NotNull(world.LastResult);
        Assert.False(world.LastResult.Succeeded);
        Assert.Equal(error, world.LastResult.Error);
    }
}
