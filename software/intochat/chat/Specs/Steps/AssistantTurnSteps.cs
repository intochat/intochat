using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Chat.Contracts;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Chat.Specs.Steps;

[Binding]
public sealed class AssistantTurnSteps(ChatWorld world)
{
    [When("I post {string}")]
    public async Task WhenIPost(string text)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        await conv.PostUserMessageAsync(new PostMessageCommand(text));
    }

    [Then("an owner-trusted turn is dispatched to {string}")]
    public void ThenOwnerTrustedTurnDispatched(string handle)
    {
        var turn = Assert.Single(world.Dispatcher.Dispatched, d => d.Turn.AgentHandle == handle).Turn;
        Assert.True(turn.Authority.IsOwnerTrusted);
        Assert.True(turn.Authority.AllowsOwnerMemory);
        Assert.True(turn.Authority.AllowsHostFilesystem);
    }

    [When("{string} streams thinking, a tool call {string}, and text {string}")]
    public async Task WhenAgentStreamsFullTurn(string handle, string toolName, string text)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        var replyId = await conv.BeginReplyAsync(handle);
        world.ActiveReplyId = replyId;

        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ThinkingDelta, "Checking workspace..."));
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ToolCallStarted, "", CallId: "call-1", ToolName: toolName, ArgumentsJson: "{}"));
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ToolCallCompleted, "2 files", CallId: "call-1", ToolName: toolName, Succeeded: true));
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, text));
        await conv.CompleteReplyAsync(replyId, modelId: "openrouter/auto");
    }

    [Then("the settled reply contains thinking, completed tool {string}, and text {string}")]
    public async Task ThenSettledReplyContainsAll(string toolName, string text)
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        var reply = Assert.Single(page.Messages, m => m.Role == "assistant");
        Assert.Equal(text, reply.Text);
        Assert.Equal("Checking workspace...", reply.ThinkingText);
        var tool = Assert.Single(reply.ToolCalls!);
        Assert.Equal(toolName, tool.ToolName);
        Assert.Equal("completed", tool.Status);
        Assert.Equal("2 files", tool.OutputPreview);
    }

    [Then("ephemeral stream signals were published for the turn")]
    public void ThenEphemeralStreamSignalsPublished()
    {
        Assert.Contains(world.SignalSink.Published, p => p.Ephemeral && p.Signal is ChatTurnStreamed);
    }

    [When("{string} starts streaming a reply")]
    public async Task WhenAgentStartsStreaming(string handle)
    {
        var conv = world.Conversation(world.ActiveThread!.Id);
        world.ActiveReplyId = await conv.BeginReplyAsync(handle);
        await conv.StreamDeltaAsync(world.ActiveReplyId, "Working...");
    }

    [When("I stop the active turn")]
    public Task WhenIStopActiveTurn() => world.Conversation(world.ActiveThread!.Id).StopActiveTurnAsync();

    [Then("the conversation has no active run")]
    public async Task ThenConversationHasNoActiveRun()
    {
        var page = await world.Conversation(world.ActiveThread!.Id).ReadPageAsync();
        Assert.Null(page.ActiveRunId);
    }

    [Then("the dispatcher received a cancellation for the turn")]
    public void ThenDispatcherReceivedCancellation()
    {
        Assert.Contains(world.Dispatcher.Cancelled, c => c.Cancel.RunId == world.ActiveReplyId);
    }
}
