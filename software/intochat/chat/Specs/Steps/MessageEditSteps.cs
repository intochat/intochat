using IntoChat.Software.Chat.Contracts;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class MessageEditSteps(ChatWorld world)
{
    private int _dispatchedCountBeforeEdit;

    [When("I edit the latest user message to {string}")]
    public async Task WhenIEditLatestUserMessage(string newText)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var page = await conv.ReadPageAsync();
        var latestUser = page.Messages.Last(static m => m.Role == "user" && !m.Deleted);
        _dispatchedCountBeforeEdit = world.Dispatcher.Dispatched.Count;
        await conv.EditMessageAsync(latestUser.EntryId, newText);
    }

    [When("I edit the first user message to {string}")]
    public async Task WhenIEditFirstUserMessage(string newText)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var page = await conv.ReadPageAsync();
        var firstUser = page.Messages.First(static m => m.Role == "user" && !m.Deleted);
        _dispatchedCountBeforeEdit = world.Dispatcher.Dispatched.Count;
        await conv.EditMessageAsync(firstUser.EntryId, newText);
    }

    [When("I delete the latest user message")]
    public async Task WhenIDeleteLatestUserMessage()
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var page = await conv.ReadPageAsync();
        var latestUser = page.Messages.Last(static m => m.Role == "user" && !m.Deleted);
        await conv.DeleteMessageAsync(latestUser.EntryId);
    }

    [Then("the latest user message has text {string} and is marked edited")]
    public async Task ThenLatestUserMessageEdited(string expectedText)
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var latestUser = page.Messages.Last(static m => m.Role == "user" && !m.Deleted);
        Assert.Equal(expectedText, latestUser.Text);
        Assert.True(latestUser.Edited);
    }

    [Then("the first user message has text {string} and is marked edited")]
    public async Task ThenFirstUserMessageEdited(string expectedText)
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var firstUser = page.Messages.First(static m => m.Role == "user" && !m.Deleted);
        Assert.Equal(expectedText, firstUser.Text);
        Assert.True(firstUser.Edited);
    }

    [Then("the conversation has {int} user message and {int} assistant messages pending rerun")]
    public async Task ThenConversationMessageCounts(int expectedUsers, int expectedAssistants)
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        Assert.Equal(expectedUsers, page.Messages.Count(static m => m.Role == "user" && !m.Deleted));
        Assert.Equal(expectedAssistants, page.Messages.Count(static m => m.Role == "assistant" && !m.Deleted));
    }

    [Then("the latest dispatched turn has prompt {string}")]
    public void ThenLatestDispatchedTurnHasPrompt(string expectedPrompt)
    {
        Assert.True(world.Dispatcher.Dispatched.Count > _dispatchedCountBeforeEdit);
        var latest = world.Dispatcher.Dispatched.Last();
        Assert.Equal(expectedPrompt, latest.Turn.Prompt);
    }

    [Then("no additional assistant turn was dispatched for the edit")]
    public void ThenNoAdditionalTurnDispatched()
    {
        Assert.Equal(_dispatchedCountBeforeEdit, world.Dispatcher.Dispatched.Count);
    }

    [Then("the latest message is marked deleted with empty text")]
    public async Task ThenLatestMessageMarkedDeleted()
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var latest = page.Messages.Last();
        Assert.True(latest.Deleted);
        Assert.Equal(string.Empty, latest.Text);
    }

    [Then("the latest dispatched turn history excludes deleted messages")]
    public void ThenDispatchedHistoryExcludesDeleted()
    {
        var latest = world.Dispatcher.Dispatched.Last();
        Assert.DoesNotContain(latest.History, static h => string.Equals(h.Text, "Accidental message", StringComparison.Ordinal));
        Assert.Contains(latest.History, static h => string.Equals(h.Text, "Actual question", StringComparison.Ordinal));
    }

    [Then("editing or deleting the latest user message fails while streaming")]
    public async Task ThenEditOrDeleteFailsWhileStreaming()
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var page = await conv.ReadPageAsync();
        var latestUser = page.Messages.Last(static m => m.Role == "user" && !m.Deleted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => conv.EditMessageAsync(latestUser.EntryId, "Revised"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => conv.DeleteMessageAsync(latestUser.EntryId));
    }
}
