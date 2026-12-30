using System.Text.Json;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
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

    private static string ExtractPendingClientMessageId(string viewJson)
    {
        using var doc = JsonDocument.Parse(viewJson);
        return FindPendingKey(doc.RootElement)
            ?? throw new InvalidOperationException("No pending chatBubble key found in view JSON.");
    }

    private static string? FindPendingKey(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            if (el.TryGetProperty("key", out var keyProp)
                && keyProp.ValueKind == JsonValueKind.String
                && keyProp.GetString() is { } key
                && key.StartsWith("msg:pending:", StringComparison.Ordinal))
            {
                return key["msg:pending:".Length..];
            }

            foreach (var prop in el.EnumerateObject())
            {
                var found = FindPendingKey(prop.Value);
                if (found is not null) { return found; }
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                var found = FindPendingKey(item);
                if (found is not null) { return found; }
            }
        }

        return null;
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
        var failedPub = await screen.Read();
        Assert.NotNull(failedPub);
        var failedJson = failedPub!.View.GetRawText();
        var pendingId = ExtractPendingClientMessageId(failedJson);
        Assert.Equal(firstClientId, pendingId);
        Assert.Contains("\"failed\":true", failedJson, StringComparison.Ordinal);

        // Retry with same ClientMessageId succeeds.
        shouldFail = false;
        await screen.On(new ChatScreenRetryMessage(pendingId));
        var sentPub = await screen.Read();
        Assert.NotNull(sentPub);
        Assert.DoesNotContain("\"failed\":true", sentPub!.View.GetRawText(), StringComparison.Ordinal);

        // Failed send -> Edit restores draft and bumps DraftRevision.
        shouldFail = true;
        await screen.On(new ChatScreenSendPrompt("Draft to edit"));
        await screen.On(new ChatScreenEditFailedMessage());
        var draftPub = await screen.Read();
        Assert.NotNull(draftPub);
        var draftJson = draftPub!.View.GetRawText();
        Assert.Contains("Draft to edit", draftJson, StringComparison.Ordinal);
        Assert.Contains("\"draftRevision\":1", draftJson, StringComparison.Ordinal);
    }
}
