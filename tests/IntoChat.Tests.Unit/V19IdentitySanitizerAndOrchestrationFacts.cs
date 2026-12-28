using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Settings;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Chat.Internal;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.Tests.Unit;

public sealed class V19IdentitySanitizerAndOrchestrationFacts
{
    [Fact]
    public async Task ReasoningStreamSanitizer_StripsOrphanClosingThinkTagAndPreamble()
    {
        var inner = new StubChatClient("起来\nOkay, the user asked who I am.\n</think>\n\nHello! I'm Ino, your personal AI assistant in IntoChat.");
        var sanitizer = new ReasoningStreamSanitizerChatClient(inner);

        var response = await sanitizer.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Hey, who are you?")],
            cancellationToken: TestContext.Current.CancellationToken);

        var msg = Assert.Single(response.Messages);
        var visible = string.Concat(msg.Contents.OfType<TextContent>().Select(static c => c.Text));
        var reasoning = string.Concat(msg.Contents.OfType<TextReasoningContent>().Select(static c => c.Text));

        Assert.Equal("Hello! I'm Ino, your personal AI assistant in IntoChat.", visible);
        Assert.DoesNotContain("</think>", visible, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Okay, the user asked who I am.", reasoning, StringComparison.Ordinal);
    }

    [Fact]
    public void Conversation_SanitizeFinalReply_MovesOrphanCloseTagIntoThinking()
    {
        var (clean, thinking) = Conversation.SanitizeFinalReply(
            "起来\nInternal reasoning...\n</think>\n\nHi! I'm Ino.",
            "Prior thought.");

        Assert.Equal("Hi! I'm Ino.", clean);
        Assert.NotNull(thinking);
        Assert.Contains("Prior thought.", thinking, StringComparison.Ordinal);
        Assert.Contains("Internal reasoning...", thinking, StringComparison.Ordinal);
    }

    [Fact]
    public void UserSettingsState_DefaultsAssistantNameToIno_AndPreferencesPatchSupportsRename()
    {
        var defaults = new UserSettingsState();
        Assert.Equal("Ino", defaults.AssistantName);

        var patch = new PreferencesPatch(AssistantName: "Nova");
        Assert.False(patch.IsEmpty);
        Assert.Equal("Nova", patch.AssistantName);
    }

    [Fact]
    public void MemoryContext_RecordCarriesCleanRulesPreferencesAndMemories()
    {
        var ctx = new MemoryContext(["Be concise"], ["Assistant Name: Nova"], [], "Preferences:\n- Assistant Name: Nova");
        Assert.Single(ctx.Rules);
        Assert.Single(ctx.Preferences);
        Assert.Contains("Nova", ctx.PromptBlock, StringComparison.Ordinal);
    }

    private sealed class StubChatClient(string replyText) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replyText)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, replyText);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
