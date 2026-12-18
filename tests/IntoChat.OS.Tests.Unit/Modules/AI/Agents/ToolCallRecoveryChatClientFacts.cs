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
    public async Task GetResponseAsync_RecoversFencedShAndTextRegisteredToolCallsOnly()
    {
        var inner = new FakeChatClient(
            "```sh\nscreen_compose(title=\"Calculator\", kind: \"calculator\")\n```\n" +
            "```sh\necho hello\n```");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string title, string kind) => $"{title}:{kind}", name: "screen_compose")],
        };

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "vibe me a calculator")], options, Ct);

        var msg = Assert.Single(response.Messages);
        var call = Assert.Single(msg.Contents.OfType<FunctionCallContent>());
        Assert.Equal("screen_compose", call.Name);
        Assert.NotNull(call.Arguments);
        Assert.Equal("Calculator", call.Arguments!["title"]?.ToString());
        Assert.Equal("calculator", call.Arguments!["kind"]?.ToString());
        Assert.Contains("echo hello", msg.Text, StringComparison.Ordinal);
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

    private sealed class FakeChatClient(string replyText) : IChatClient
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
            yield return new ChatResponseUpdate(ChatRole.Assistant, replyText);
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
