using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ChatScreenFailedSendFacts
{
    [Fact]
    public async Task FailedSend_PreservesTextAndAttachments_AndInlineRetryResendsPayload()
    {
        var fake = new FakeConversation { FailNextSend = new InvalidOperationException("Gateway unavailable") };
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>(), _ => fake);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);

        await screen.On(new ChatScreenAttachFile("report.pdf"));
        await screen.On(new ChatScreenSendPrompt("Summarize this report"));

        Assert.Single(fake.PostedCommands);
        var firstAttempt = fake.PostedCommands[0];
        Assert.Equal("Summarize this report", firstAttempt.Text);
        Assert.NotNull(firstAttempt.AttachmentPaths);
        Assert.Equal(["report.pdf"], firstAttempt.AttachmentPaths);
        Assert.False(string.IsNullOrWhiteSpace(firstAttempt.ClientMessageId));

        var failedView = await screen.Read();
        Assert.NotNull(failedView);
        var failedJson = failedView!.View.GetRawText();
        Assert.Contains("\"failed\":true", failedJson, StringComparison.Ordinal);
        Assert.Contains("Gateway unavailable", failedJson, StringComparison.Ordinal);
        Assert.Contains("report.pdf", failedJson, StringComparison.Ordinal);
        Assert.Contains("chat.screen.retry-failed-send", failedJson, StringComparison.Ordinal);
        Assert.Contains("chat.screen.edit-failed-send", failedJson, StringComparison.Ordinal);
        Assert.Contains("btn:banner-retry", failedJson, StringComparison.Ordinal);

        // Retry should succeed and reuse the exact original payload and ClientMessageId.
        fake.FailNextSend = null;
        await screen.On(new ChatScreenRetryFailedSend(firstAttempt.ClientMessageId!));

        Assert.Equal(2, fake.PostedCommands.Count);
        var retryAttempt = fake.PostedCommands[1];
        Assert.Equal(firstAttempt.Text, retryAttempt.Text);
        Assert.Equal(firstAttempt.AttachmentPaths, retryAttempt.AttachmentPaths);
        Assert.Equal(firstAttempt.ClientMessageId, retryAttempt.ClientMessageId);

        var recoveredView = await screen.Read();
        Assert.NotNull(recoveredView);
        var recoveredJson = recoveredView!.View.GetRawText();
        Assert.DoesNotContain("\"failed\":true", recoveredJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:banner-retry", recoveredJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BannerTryAgain_WithEmptyId_ResendsLatestFailedSend()
    {
        var fake = new FakeConversation { FailNextSend = new InvalidOperationException("Offline") };
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>(), _ => fake);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);

        await screen.On(new ChatScreenSendPrompt("First prompt"));
        fake.FailNextSend = null;

        await screen.On(new ChatScreenRetryFailedSend());

        Assert.Equal(2, fake.PostedCommands.Count);
        Assert.Equal("First prompt", fake.PostedCommands[1].Text);
        Assert.Equal(fake.PostedCommands[0].ClientMessageId, fake.PostedCommands[1].ClientMessageId);
    }

    [Fact]
    public async Task EditFailedSend_RestoresTextAndMergesAttachmentsWithoutDuplicates()
    {
        var fake = new FakeConversation { FailNextSend = new InvalidOperationException("Timeout") };
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>(), _ => fake);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);

        await screen.On(new ChatScreenAttachFile("a.txt"));
        await screen.On(new ChatScreenAttachFile("b.txt"));
        await screen.On(new ChatScreenSendPrompt("Unsent draft"));

        var failedId = fake.PostedCommands[0].ClientMessageId!;

        // Stage a duplicate and a new attachment before clicking Edit.
        await screen.On(new ChatScreenAttachFile("b.txt"));
        await screen.On(new ChatScreenAttachFile("c.txt"));
        await screen.On(new ChatScreenEditFailedSend(failedId));

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();
        Assert.DoesNotContain("\"failed\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:banner-retry", json, StringComparison.Ordinal);
        Assert.Contains("\"value\":\"Unsent draft\"", json, StringComparison.Ordinal);
        Assert.Contains("\"a.txt\"", json, StringComparison.Ordinal);
        Assert.Contains("\"b.txt\"", json, StringComparison.Ordinal);
        Assert.Contains("\"c.txt\"", json, StringComparison.Ordinal);

        // Verify no duplicate "b.txt" in composer attachments.
        using var doc = JsonDocument.Parse(json);
        var attachments = FindComposerAttachments(doc.RootElement);
        Assert.Equal(["b.txt", "c.txt", "a.txt"], attachments);
    }

    [Fact]
    public async Task ServerEchoReconciliation_RemovesFailedEntryWhenClientMessageIdArrives()
    {
        var fake = new FakeConversation { FailNextSend = new InvalidOperationException("Local timeout") };
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>(), _ => fake);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);

        await screen.On(new ChatScreenSendPrompt("Timed out locally"));
        var clientMessageId = fake.PostedCommands[0].ClientMessageId!;

        // Simulate the server having actually persisted the message.
        fake.ServerMessages.Add(new ChatMessageDto(
            EntryId: "m-1",
            Role: "user",
            AuthorId: "owner",
            AuthorName: "Owner",
            Text: "Timed out locally",
            At: DateTimeOffset.UnixEpoch,
            ClientMessageId: clientMessageId));

        await screen.OnConversationChanged(1);

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();
        Assert.DoesNotContain("\"failed\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:banner-retry", json, StringComparison.Ordinal);
        Assert.Contains("Timed out locally", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThreadSwitch_ClearsErrorBannerAndRestoredDraft()
    {
        var fake = new FakeConversation { FailNextSend = new InvalidOperationException("Send error") };
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>(), _ => fake);
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);

        await screen.On(new ChatScreenSendPrompt("Broken on main"));
        await screen.On(new ChatScreenSelectThread("other-thread"));

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();
        Assert.DoesNotContain("banner:chat-error", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"failed\":true", json, StringComparison.Ordinal);
    }

    private static string[] FindComposerAttachments(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("kind", out var kind)
                && kind.GetString() == "chatComposer"
                && element.TryGetProperty("attachments", out var atts)
                && atts.ValueKind == JsonValueKind.Array)
            {
                return [.. atts.EnumerateArray().Select(static e => e.GetString() ?? string.Empty)];
            }

            foreach (var prop in element.EnumerateObject())
            {
                var found = FindComposerAttachments(prop.Value);
                if (found.Length > 0) { return found; }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindComposerAttachments(item);
                if (found.Length > 0) { return found; }
            }
        }

        return [];
    }

    private sealed class FakeConversation : IConversation
    {
        public Exception? FailNextSend { get; set; }
        public List<PostMessageCommand> PostedCommands { get; } = [];
        public List<ChatMessageDto> ServerMessages { get; } = [];

        public Task InitializeAsync(InitializeConversationCommand command, CancellationToken ct = default) => Task.CompletedTask;

        public Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default) =>
            Task.FromResult(new ChatThreadPageDto(
                ThreadId: "main",
                Title: "New chat",
                Kind: ThreadKind.DirectAssistant,
                TrustPosture: ThreadTrustPosture.OwnerTrusted,
                Messages: [.. ServerMessages],
                Revision: ServerMessages.Count));

        public Task<ChatMessageDto> PostUserMessageAsync(PostMessageCommand command, CancellationToken ct = default)
        {
            PostedCommands.Add(command);
            if (FailNextSend is not null)
            {
                throw FailNextSend;
            }

            var msg = new ChatMessageDto(
                EntryId: $"m-{ServerMessages.Count + 1}",
                Role: "user",
                AuthorId: "owner",
                AuthorName: "Owner",
                Text: command.Text,
                At: DateTimeOffset.UnixEpoch,
                ClientMessageId: command.ClientMessageId,
                AttachmentPaths: command.AttachmentPaths);
            ServerMessages.Add(msg);
            return Task.FromResult(msg);
        }

        public Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
            => Task.FromResult("r-1");

        public Task StreamEventAsync(AgentTurnStreamEvent evt, CancellationToken ct = default) => Task.CompletedTask;
        public Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default) => Task.CompletedTask;
        public Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task FailReplyAsync(string replyId, string reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task StopActiveTurnAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task AnswerCardAsync(string cardId, bool approved, IReadOnlyDictionary<string, string>? editedFields = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task ReactAsync(string entryId, string emoji, bool remove = false, CancellationToken ct = default) => Task.CompletedTask;
        public Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteMessageAsync(string entryId, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetExplicitModelAsync(ModelId? explicitModel, CancellationToken ct = default) => Task.CompletedTask;
        public Task RenameAsync(string title, CancellationToken ct = default) => Task.CompletedTask;
        public Task SubscribeAsync(IConversationObserver observer) => Task.CompletedTask;
        public Task UnsubscribeAsync(IConversationObserver observer) => Task.CompletedTask;
        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default) => AsyncEnumerable.Empty<Impulse<Signal>>();
        public Task Connect(SynapseEdge synapse, CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }
}
