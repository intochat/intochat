using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using IntoChat.Testing;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class FailedMessageRetryFacts
{
    private static async Task<ChatScreen> CreateOpenScreenAsync()
    {
        var screen = new ChatScreen(new InMemoryNeuronState<ChatScreenState>());
        await screen.OnActivateAsync(CancellationToken.None);
        _ = await screen.Open();
        return screen;
    }

    [Fact]
    public async Task FailedSend_RetainsPendingMessage_RetriesWithSameClientId_AndRestoresDraftOnEdit()
    {
        var screen = await CreateOpenScreenAsync();

        string? firstClientId = null;
        var shouldFail = true;
        screen.PostMessageOverride = (_, cmd) =>
        {
            firstClientId ??= cmd.ClientMessageId;
            if (shouldFail)
            {
                throw new TimeoutException("timed out");
            }

            Assert.Equal(firstClientId, cmd.ClientMessageId);
            return Task.FromResult(new ChatMessageDto(
                EntryId: "m-1",
                Role: "user",
                AuthorId: "owner",
                AuthorName: "Owner",
                Text: cmd.Text,
                At: new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero),
                ClientMessageId: cmd.ClientMessageId));
        };

        await screen.On(new ChatScreenSendPrompt("Hello world"));
        var failedView = ViewQuery.From(await screen.Read());
        var pendingBubble = failedView.Find(
            static n => n.Kind == "chatBubble" && n.Key?.StartsWith("msg:pending:", StringComparison.Ordinal) == true,
            "pending chatBubble");
        var pendingId = pendingBubble.Key!["msg:pending:".Length..];
        Assert.Equal(firstClientId, pendingId);
        pendingBubble.AssertBool("failed", true);

        // Retry with same ClientMessageId succeeds.
        shouldFail = false;
        await screen.On(new ChatScreenRetryMessage(pendingId));
        var sentView = ViewQuery.From(await screen.Read());
        Assert.DoesNotContain(sentView.FindByKind("chatBubble"), static b => b.GetBool("failed") == true);

        // Failed send -> Edit restores draft and bumps DraftRevision.
        shouldFail = true;
        await screen.On(new ChatScreenSendPrompt("Draft to edit"));
        await screen.On(new ChatScreenEditFailedMessage());
        var draftView = ViewQuery.From(await screen.Read());
        var composer = draftView.SingleByKind("chatComposer");
        composer.AssertString("value", "Draft to edit");
        composer.AssertInt32("draftRevision", 1);
    }
}
