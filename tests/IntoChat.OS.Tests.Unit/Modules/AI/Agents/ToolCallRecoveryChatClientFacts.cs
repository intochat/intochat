using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Agents;

public sealed class ToolCallRecoveryChatClientFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetResponseAsync_ValidatesRecoveredToolNamesAgainstOptionsTools()
    {
        var inner = new FakeChatClient(
            "<tool_call>{\"name\":\"ino_workbench_prepare_worktree\",\"arguments\":{\"goal\":\"calc\"}}</tool_call>\n" +
            "<tool_call>{\"name\":\"screen_compose\",\"arguments\":{\"title\":\"Calculator\"}}</tool_call>");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string title) => title, name: "screen_compose")],
        };

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "vibe me a calculator")], options, Ct);

        var msg = Assert.Single(response.Messages);
        var call = Assert.Single(msg.Contents.OfType<FunctionCallContent>());
        Assert.Equal("screen_compose", call.Name);
        Assert.DoesNotContain(msg.Contents.OfType<FunctionCallContent>(), static c => c.Name == "ino_workbench_prepare_worktree");
    }

    [Fact]
    public async Task GetResponseAsync_RetriesOnceWithToolUnavailableFeedbackOnUnknownFencedShPseudoCall()
    {
        var inner = new FakeChatClient(
            "```sh\nui_screens_act(action=\"open\", target=\"calc\")\n```",
            "I opened the calculator using screen_compose.");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Temperature = 0.7f,
            TopP = 0.9f,
            Tools = [AIFunctionFactory.Create((string title) => title, name: "screen_compose")],
        };

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "vibe me a calculator")], options, Ct);

        Assert.Equal(2, inner.CallCount);
        Assert.NotNull(inner.LastOptions);
        Assert.True(inner.LastOptions!.Temperature <= 0.1f);
        Assert.True(inner.LastOptions!.TopP <= 0.5f);
        Assert.Contains(inner.LastMessages, static m => m.Text.Contains("tool_unavailable", StringComparison.Ordinal)
            && m.Text.Contains("screen_compose", StringComparison.Ordinal)
            && m.Text.Contains("tools_search", StringComparison.Ordinal));
        Assert.DoesNotContain("```sh", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetResponseAsync_EnforcesLowTemperatureAndTopPOnlyWhenToolsAreActive()
    {
        var inner = new FakeChatClient("Hello!");
        var client = new ToolCallRecoveryChatClient(inner);
        var noToolOptions = new ChatOptions { Temperature = 0.8f, TopP = 0.95f };

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], noToolOptions, Ct);
        Assert.Equal(0.8f, inner.LastOptions?.Temperature);
        Assert.Equal(0.95f, inner.LastOptions?.TopP);
    }

    [Fact]
    public void ChatAssistantDefinition_IncludesTurn1ScreenComposeDirective()
    {
        var def = ChatAssistantDefinition.For(settings: null);
        Assert.Contains("screen_compose", def.Instructions, StringComparison.Ordinal);
        Assert.Contains("Turn 1", def.Instructions, StringComparison.Ordinal);
    }

    [Fact]
    public void SelfModelConstitution_DoesNotInjectWorktreeOrUiScreensActTools()
    {
        var arena = new ResonanceArena();
        var zettels = new List<ZettelKnotRecord>();

        var seeded = IntoChatSelfModelConstitution.SeedInMemoryIfMissing(
            arena,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            (z, _) => zettels.Add(z));

        Assert.True(seeded > 0);
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:ino_workbench_prepare_worktree"));
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:ui_screens_act"));
        Assert.DoesNotContain(zettels, static z => z.Summary.Contains("ino_workbench_prepare_worktree", StringComparison.Ordinal));
    }

    private sealed class FakeChatClient(params string[] replies) : IChatClient
    {
        public int CallCount { get; private set; }
        public ChatOptions? LastOptions { get; private set; }
        public List<ChatMessage> LastMessages { get; private set; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            LastMessages = [.. messages];
            var text = replies[Math.Min(CallCount++, replies.Length - 1)];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            LastMessages = [.. messages];
            var text = replies[Math.Min(CallCount++, replies.Length - 1)];
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
