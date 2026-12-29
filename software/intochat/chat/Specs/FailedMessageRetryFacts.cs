using System.Net.Http;
using System.Text.Json;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Internal;
using Xunit;

namespace IntoChat.Software.Chat.Specs;

public sealed class FailedMessageRetryFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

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
    public async Task SendFailure_RetainsMessageAndAttachmentsInTimeline_AndWiresBannerRetryToSendRetry()
    {
        var screen = await CreateOpenScreenAsync();
        screen.PostMessageOverride = (_, _) => Task.FromException<ChatMessageDto>(new HttpRequestException("offline"));

        await screen.On(new ChatScreenAttachFile("quarterly-report.pdf"));
        await screen.On(new ChatScreenAttachFile("budget.xlsx"));
        await screen.On(new ChatScreenSendPrompt("Please summarize these two files."));

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();

        var clientMsgId = ExtractPendingClientMessageId(json);
        Assert.Contains("Please summarize these two files.", json, StringComparison.Ordinal);
        Assert.Contains("quarterly-report.pdf", json, StringComparison.Ordinal);
        Assert.Contains("budget.xlsx", json, StringComparison.Ordinal);
        Assert.Contains("\"failed\":true", json, StringComparison.Ordinal);
        Assert.Contains("Could not reach the server", json, StringComparison.Ordinal);
        Assert.Contains($"\"key\":\"btn:retry:{clientMsgId}\"", json, StringComparison.Ordinal);
        Assert.Contains($"\"key\":\"btn:edit:{clientMsgId}\"", json, StringComparison.Ordinal);
        Assert.Contains($"\"key\":\"btn:remove:{clientMsgId}\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"banner:chat-error\"", json, StringComparison.Ordinal);
        Assert.Contains("\"signal\":\"chat.screen.retry-message\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"signal\":\"chat.screen.refresh-thread\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetryFailedMessage_ReusesOriginalClientMessageIdAndAttachments_AndClearsFailedStateOnSuccess()
    {
        var screen = await CreateOpenScreenAsync();
        var attempts = new List<PostMessageCommand>();
        var shouldFail = true;
        var persisted = new List<ChatMessageDto>();

        screen.PostMessageOverride = (_, cmd) =>
        {
            attempts.Add(cmd);
            if (shouldFail)
            {
                return Task.FromException<ChatMessageDto>(new TimeoutException("timed out"));
            }

            var saved = new ChatMessageDto(
                EntryId: "m-1",
                Role: "user",
                AuthorId: "owner",
                AuthorName: "Owner",
                Text: cmd.Text,
                At: FixedNow,
                ClientMessageId: cmd.ClientMessageId,
                AttachmentPaths: cmd.AttachmentPaths);
            persisted.Add(saved);
            return Task.FromResult(saved);
        };
        screen.ReadPageOverride = threadId => Task.FromResult(new ChatThreadPageDto(
            ThreadId: threadId,
            Title: "Main",
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Messages: [.. persisted],
            Revision: persisted.Count));

        await screen.On(new ChatScreenAttachFile("spec.md"));
        await screen.On(new ChatScreenSendPrompt("Ship this change."));

        var failedJson = (await screen.Read())!.View.GetRawText();
        var clientMsgId = ExtractPendingClientMessageId(failedJson);
        Assert.Single(attempts);
        Assert.Equal(clientMsgId, attempts[0].ClientMessageId);
        Assert.Equal(["spec.md"], attempts[0].AttachmentPaths!);

        shouldFail = false;
        await screen.On(new ChatScreenRetryMessage(clientMsgId));

        Assert.Equal(2, attempts.Count);
        Assert.Equal(clientMsgId, attempts[1].ClientMessageId);
        Assert.Equal("Ship this change.", attempts[1].Text);
        Assert.Equal(["spec.md"], attempts[1].AttachmentPaths!);

        var okJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("\"failed\":true", okJson, StringComparison.Ordinal);
        Assert.DoesNotContain("banner:chat-error", okJson, StringComparison.Ordinal);
        Assert.Contains("Ship this change.", okJson, StringComparison.Ordinal);
        Assert.Contains("spec.md", okJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetryFailedMessage_PreventsDuplicateConcurrentRetryWhileInFlight()
    {
        var screen = await CreateOpenScreenAsync();
        var attempts = 0;
        var gate = new TaskCompletionSource<ChatMessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);

        screen.PostMessageOverride = (_, cmd) =>
        {
            attempts++;
            if (attempts == 1)
            {
                return Task.FromException<ChatMessageDto>(new HttpRequestException("transient"));
            }

            return gate.Task;
        };

        await screen.On(new ChatScreenSendPrompt("Do not duplicate me"));
        var clientMsgId = ExtractPendingClientMessageId((await screen.Read())!.View.GetRawText());

        var retry1 = screen.On(new ChatScreenRetryMessage(clientMsgId));
        var retry2 = screen.On(new ChatScreenRetryMessage(clientMsgId));

        await retry2;
        Assert.Equal(2, attempts);

        gate.SetResult(new ChatMessageDto("m-1", "user", "owner", "Owner", "Do not duplicate me", FixedNow, ClientMessageId: clientMsgId));
        await retry1;

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task EditFailedMessage_RestoresTextAndAttachmentsToComposer_AndRemovesFailedBubble()
    {
        var screen = await CreateOpenScreenAsync();
        screen.PostMessageOverride = (_, _) => Task.FromException<ChatMessageDto>(new HttpRequestException("offline"));

        await screen.On(new ChatScreenAttachFile("diagram.png"));
        await screen.On(new ChatScreenSendPrompt("Original draft text"));

        var failedJson = (await screen.Read())!.View.GetRawText();
        var clientMsgId = ExtractPendingClientMessageId(failedJson);

        await screen.On(new ChatScreenEditFailedMessage(clientMsgId));

        var restoredJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain($"msg:pending:{clientMsgId}", restoredJson, StringComparison.Ordinal);
        Assert.DoesNotContain("banner:chat-error", restoredJson, StringComparison.Ordinal);
        Assert.Contains("\"value\":\"Original draft text\"", restoredJson, StringComparison.Ordinal);
        Assert.Contains("\"draftRevision\":1", restoredJson, StringComparison.Ordinal);
        Assert.Contains("diagram.png", restoredJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RemoveFailedMessage_DeletesFailedBubble_AndClearsSendErrorBanner()
    {
        var screen = await CreateOpenScreenAsync();
        screen.PostMessageOverride = (_, _) => Task.FromException<ChatMessageDto>(new HttpRequestException("offline"));

        await screen.On(new ChatScreenSendPrompt("Discard this failed message"));
        var failedJson = (await screen.Read())!.View.GetRawText();
        var clientMsgId = ExtractPendingClientMessageId(failedJson);

        await screen.On(new ChatScreenRemoveFailedMessage(clientMsgId));

        var afterJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("Discard this failed message", afterJson, StringComparison.Ordinal);
        Assert.DoesNotContain("banner:chat-error", afterJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchingThreads_PreservesFailedMessagePerThread_UntilRetriedOrRemoved()
    {
        var screen = await CreateOpenScreenAsync();
        screen.PostMessageOverride = (_, _) => Task.FromException<ChatMessageDto>(new HttpRequestException("offline"));

        await screen.On(new ChatScreenSendPrompt("Failed on main thread"));
        var mainFailedJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("Failed on main thread", mainFailedJson, StringComparison.Ordinal);

        await screen.On(new ChatScreenSelectThread("thread-b"));
        var threadBJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain("Failed on main thread", threadBJson, StringComparison.Ordinal);
        Assert.DoesNotContain("banner:chat-error", threadBJson, StringComparison.Ordinal);

        await screen.On(new ChatScreenSelectThread("main"));
        var mainAgainJson = (await screen.Read())!.View.GetRawText();
        Assert.Contains("Failed on main thread", mainAgainJson, StringComparison.Ordinal);
        Assert.Contains("banner:chat-error", mainAgainJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reconciliation_RemovesFailedEntryAutomatically_WhenServerConfirmsClientMessageId()
    {
        var screen = await CreateOpenScreenAsync();
        string? capturedClientId = null;

        screen.PostMessageOverride = (_, cmd) =>
        {
            capturedClientId = cmd.ClientMessageId;
            return Task.FromException<ChatMessageDto>(new HttpRequestException("response dropped after persist"));
        };

        await screen.On(new ChatScreenSendPrompt("Persisted despite dropped response"));
        Assert.NotNull(capturedClientId);
        Assert.Contains("\"failed\":true", (await screen.Read())!.View.GetRawText(), StringComparison.Ordinal);

        screen.ReadPageOverride = threadId => Task.FromResult(new ChatThreadPageDto(
            ThreadId: threadId,
            Title: "Main",
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Messages:
            [
                new ChatMessageDto(
                    EntryId: "m-persisted",
                    Role: "user",
                    AuthorId: "owner",
                    AuthorName: "Owner",
                    Text: "Persisted despite dropped response",
                    At: FixedNow,
                    ClientMessageId: capturedClientId),
            ],
            Revision: 1));

        await screen.On(new ChatScreenRefreshThread());

        var reconciledJson = (await screen.Read())!.View.GetRawText();
        Assert.DoesNotContain($"msg:pending:{capturedClientId}", reconciledJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"failed\":true", reconciledJson, StringComparison.Ordinal);
        Assert.DoesNotContain("banner:chat-error", reconciledJson, StringComparison.Ordinal);
        Assert.Contains("msg:user:m-persisted", reconciledJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThreadLoadError_WiresBannerRetryToRefreshThread_InsteadOfMessageRetry()
    {
        var screen = await CreateOpenScreenAsync();
        screen.ReadPageOverride = _ => Task.FromException<ChatThreadPageDto>(new TimeoutException("load failed"));

        await screen.On(new ChatScreenRefreshThread());

        var json = (await screen.Read())!.View.GetRawText();
        Assert.Contains("\"key\":\"banner:chat-error\"", json, StringComparison.Ordinal);
        Assert.Contains("\"signal\":\"chat.screen.refresh-thread\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"signal\":\"chat.screen.retry-message\"", json, StringComparison.Ordinal);
    }
}
