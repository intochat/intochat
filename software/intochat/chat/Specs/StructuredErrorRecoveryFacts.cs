using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class StructuredErrorRecoveryFacts
{
    [Fact]
    public async Task Conversation_FailReplyAsync_PreservesToolsAndThinking_MarksRunningToolsFailed_AndStoresMetadata()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var world = new ChatWorld();
        await world.BootAsync();

        var thread = await world.History.CreateAssistantThreadAsync("Error recovery thread", ChatDefaults.DefaultAgentId, ct: ct);
        var conv = world.Conversation(thread.Id);

        _ = await conv.PostUserMessageAsync(new PostMessageCommand("Check my calendar", TriggerAssistant: false), ct);
        var replyId = await conv.BeginReplyAsync(ChatDefaults.DefaultAgentId, ct: ct);

        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ThinkingDelta, "Inspecting tools..."), ct);
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ToolCallStarted, CallId: "c1", ToolName: "tasks_list", ArgumentsJson: "{}"), ct);
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ToolCallCompleted, Text: "[]", CallId: "c1", ToolName: "tasks_list", Succeeded: true), ct);
        await conv.StreamEventAsync(new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ToolCallStarted, CallId: "c2", ToolName: "calendar_read", ArgumentsJson: "{}"), ct);

        await conv.FailReplyAsync(
            replyId,
            new AgentTurnFailure(
                Code: AgentTurnErrorCodes.ProviderUnavailable,
                UserMessage: "The AI provider is temporarily unavailable. Retry in a moment or switch to another model.",
                TechnicalDetail: "HTTP 503 Service Unavailable"),
            ct);

        var page = await conv.ReadPageAsync(ct: ct);
        Assert.Null(page.ActiveRunId);
        Assert.Equal(2, page.Messages.Length);

        var errMsg = page.Messages[1];
        Assert.True(errMsg.IsError);
        Assert.Equal(AgentTurnErrorCodes.ProviderUnavailable, errMsg.ErrorCode);
        Assert.Equal("HTTP 503 Service Unavailable", errMsg.ErrorDetail);
        Assert.Equal("Inspecting tools...", errMsg.ThinkingText);
        Assert.NotNull(errMsg.ToolCalls);
        Assert.Equal(2, errMsg.ToolCalls!.Length);
        Assert.Equal("completed", errMsg.ToolCalls[0].Status);
        Assert.Equal("failed", errMsg.ToolCalls[1].Status);
    }

    [Fact]
    public async Task Conversation_RetryTurnAsync_ReDispatchesWithoutDuplicatingUser_RespectsActiveRunAndTrustPosture()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var world = new ChatWorld();
        await world.BootAsync();

        // 1. Owner-trusted thread with explicit model
        var thread = await world.History.CreateAssistantThreadAsync("Retry thread", ChatDefaults.DefaultAgentId, ct: ct);
        var conv = world.Conversation(thread.Id);
        await conv.SetExplicitModelAsync(new ModelId("claude-sonnet-4-6"), ct);

        var userMsg = await conv.PostUserMessageAsync(new PostMessageCommand("Explain Orleans grains"), ct);
        Assert.Single(world.Dispatcher.Dispatched);

        var replyId = await conv.BeginReplyAsync(ChatDefaults.DefaultAgentId, userMsg.EntryId, ct);

        // Retry while ActiveRunId is non-null must be ignored
        await conv.RetryTurnAsync(replyId, ct);
        Assert.Single(world.Dispatcher.Dispatched);

        // Fail the turn
        await conv.FailReplyAsync(
            replyId,
            new AgentTurnFailure(AgentTurnErrorCodes.ProviderRateLimited, "Rate limited.", "HTTP 429"),
            ct);

        // Retry now dispatches a second turn without duplicating the user message
        await conv.RetryTurnAsync(replyId, ct);
        Assert.Equal(2, world.Dispatcher.Dispatched.Count);

        var page = await conv.ReadPageAsync(ct: ct);
        Assert.Single(page.Messages, static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase));

        var retried = world.Dispatcher.Dispatched.ToArray()[1];
        Assert.Equal(userMsg.EntryId, retried.Turn.UserEntryId);
        Assert.Equal("Explain Orleans grains", retried.Turn.Prompt);
        Assert.Equal(new ModelId("claude-sonnet-4-6"), retried.Turn.ExplicitModel);
        Assert.True(retried.Turn.Authority.IsOwnerTrusted);
        Assert.DoesNotContain(retried.History, static h => h.Text.Contains("Rate limited", StringComparison.Ordinal));

        // 2. Shared room must NEVER gain owner-trusted authority on retry
        var sharedThreadId = "shared-room-retry";
        var sharedConv = world.Conversation(sharedThreadId);
        await sharedConv.InitializeAsync(
            new InitializeConversationCommand(
                Title: "Shared Room",
                Kind: ThreadKind.SharedGroupRoomE2ee,
                TrustPosture: ThreadTrustPosture.CrossBrainShared,
                OwnerBrainId: world.OwnerBrain.Value,
                LeadAgentHandle: ChatDefaults.DefaultAgentId,
                SpecialistHandles: [],
                Participants: [],
                IncludeRoomOnlyIno: true),
            ct);

        var sharedUser = await sharedConv.PostUserMessageAsync(new PostMessageCommand("@assistant summarize this"), ct);
        var sharedReplyId = await sharedConv.BeginReplyAsync(ChatDefaults.DefaultAgentId, sharedUser.EntryId, ct);
        await sharedConv.FailReplyAsync(
            sharedReplyId,
            new AgentTurnFailure(AgentTurnErrorCodes.ProviderUnavailable, "Provider unavailable.", "HTTP 503"),
            ct);

        await sharedConv.RetryTurnAsync(sharedReplyId, ct);
        var sharedRetry = world.Dispatcher.Dispatched.ToArray().Last();
        Assert.Equal(sharedUser.EntryId, sharedRetry.Turn.UserEntryId);
        Assert.False(sharedRetry.Turn.Authority.IsOwnerTrusted);
    }

    [Theory]
    [InlineData(AgentTurnErrorCodes.NoProviderConfigured, true)]
    [InlineData(AgentTurnErrorCodes.ProviderAuthFailed, true)]
    [InlineData(AgentTurnErrorCodes.ProviderBillingLimit, true)]
    [InlineData(AgentTurnErrorCodes.ProviderRateLimited, false)]
    [InlineData(AgentTurnErrorCodes.ProviderUnavailable, false)]
    [InlineData(AgentTurnErrorCodes.TurnTimedOut, false)]
    [InlineData(AgentTurnErrorCodes.UnknownError, false)]
    public async Task ChatScreen_RendersTailoredErrorBannerAndActions_AndHandlesRetryAndSwitchModel(
        string errorCode,
        bool expectsOpenSettings)
    {
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        var failedMsg = new ChatMessageDto(
            EntryId: "r-fail-1",
            Role: "assistant",
            AuthorId: "ino",
            AuthorName: "Ino",
            Text: "Plain language error explanation.",
            At: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
            ModelId: "system/diagnostic")
        {
            IsError = true,
            ErrorCode = errorCode,
            ErrorDetail = $"Raw technical detail for {errorCode}",
        };

        screen.ReadPageOverride = threadId => Task.FromResult(new ChatThreadPageDto(
            ThreadId: threadId,
            Title: "Test thread",
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Messages:
            [
                new ChatMessageDto("m-1", "user", "owner", "Owner", "Hello", new DateTimeOffset(2026, 12, 30, 7, 59, 0, TimeSpan.Zero)),
                failedMsg,
            ],
            Revision: 2));

        string? retriedEntryId = null;
        screen.RetryTurnOverride = (_, entryId) =>
        {
            retriedEntryId = entryId;
            return Task.CompletedTask;
        };

        await screen.OnActivateAsync(CancellationToken.None);
        _ = await screen.Open();
        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();

        Assert.Contains("\"key\":\"banner:turn-error:r-fail-1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"tone\":\"error\"", json, StringComparison.Ordinal);
        Assert.Contains("Plain language error explanation.", json, StringComparison.Ordinal);
        Assert.Contains($"Raw technical detail for {errorCode}", json, StringComparison.Ordinal);
        Assert.Contains("chat.screen.retry-turn", json, StringComparison.Ordinal);
        Assert.Contains("chat.screen.toggle-router", json, StringComparison.Ordinal);

        if (expectsOpenSettings)
        {
            Assert.Contains("Open Settings", json, StringComparison.Ordinal);
            Assert.Contains("app.settings", json, StringComparison.Ordinal);
            Assert.Contains("settings.open", json, StringComparison.Ordinal);
            Assert.Contains("\"section\":\"ai\"", json, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("btn:open-settings:r-fail-1", json, StringComparison.Ordinal);
        }

        // Clicking Retry invokes RetryTurnOverride with the failed entry ID
        await screen.On(new ChatScreenRetryTurn("r-fail-1"));
        Assert.Equal("r-fail-1", retriedEntryId);

        // Clicking Switch Model opens the provider model picker popover
        await screen.On(new ChatScreenToggleRouter());
        var pickerPub = await screen.Read();
        Assert.Contains("\"popoverOpen\":true", pickerPub!.View.GetRawText(), StringComparison.Ordinal);
    }
}
