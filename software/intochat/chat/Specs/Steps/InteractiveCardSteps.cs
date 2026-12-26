using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Chat.Contracts;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class InteractiveCardSteps(ChatWorld world)
{
    [When("{string} completes the reply with card {string} titled {string}")]
    public async Task WhenAgentCompletesWithCard(string handle, string cardId, string title)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var replyId = await conv.BeginReplyAsync(handle);
        await conv.StreamDeltaAsync(replyId, "Please confirm.");
        await conv.CompleteReplyAsync(replyId, cards: [new UiCardPayload("approval", title, $"{{\"cardId\":\"{cardId}\"}}")]);
    }

    [When("I approve card {string}")]
    public Task WhenApproveCard(string cardId)
        => world.Conversation(world.ActiveThread!.Id).AnswerCardAsync(cardId, approved: true);

    [Then("card {string} has status {string}")]
    public async Task ThenCardHasStatus(string cardId, string status)
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var card = page.Messages
            .SelectMany(m => m.Cards ?? [])
            .Single(c => c.CardId == cardId);
        Assert.Equal(status, card.Status);
    }

    [Then("a CardAnswered signal was published for {string}")]
    public void ThenCardAnsweredPublished(string cardId)
    {
        Assert.Contains(world.SignalSink.Published, p => p.Signal is CardAnswered a && a.CardId == cardId && a.Approved);
    }
}
