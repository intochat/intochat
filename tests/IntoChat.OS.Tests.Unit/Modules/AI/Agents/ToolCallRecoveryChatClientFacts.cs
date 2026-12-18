using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Prompts;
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
    public void InoAssistantDefinition_IncludesTurn1ScreenComposeDirective()
    {
        var def = InoAssistantDefinition.For(settings: null);
        Assert.Contains("screen_compose", def.Instructions, StringComparison.Ordinal);
        Assert.Contains("Turn 1", def.Instructions, StringComparison.Ordinal);
        Assert.NotEmpty(InoAssistantDefinition.BuildToolDisciplineLayer(1));
        Assert.Equal(string.Empty, InoAssistantDefinition.BuildToolDisciplineLayer(0));
    }

    [Fact]
    public void SelfModelConstitution_UsesCanonicalScreenToolsAndZeroCodeFences()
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
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:ui_screens_list"));
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:ui_screens_read"));
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:apps_app2_replace"));
        Assert.DoesNotContain(zettels, static z => z.TiedKnotIds.Contains("tool:artcraft_studio_run_tool"));
        Assert.DoesNotContain(zettels, static z => z.Summary.Contains("ino_workbench_prepare_worktree", StringComparison.Ordinal));
        Assert.DoesNotContain(zettels, static z => z.Summary.Contains("```", StringComparison.Ordinal));
        Assert.Contains(zettels, static z => z.TiedKnotIds.Contains("tool:screen_compose") && z.TiedKnotIds.Contains("tool:screen_read") && z.TiedKnotIds.Contains("tool:screen_act"));
        Assert.Contains(zettels, static z => z.TiedKnotIds.Contains("tool:artcraft_activate_studio"));
    }

    [Fact]
    public void KnotTopologyProjector_IntersectsToolsWithActiveTools()
    {
        var arena = new ResonanceArena();
        var zettels = new Dictionary<string, ZettelKnotRecord>(StringComparer.Ordinal);
        IntoChatSelfModelConstitution.SeedInMemoryIfMissing(
            arena,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            (z, _) => zettels[z.KnotId] = z);

        var wave = arena.Propagate([("knot:screen", 1.0f), ("tool:screen_compose", 0.9f), ("tool:stale_ghost_tool", 0.9f)], learnHebbian: false, computeFractalDimension: false);
        var activeTools = new HashSet<string>(["screen_compose"], StringComparer.Ordinal);

        var (block, preferred) = KnotTopologyProjector.ProjectSettledWave(arena, zettels, wave, activeTools);

        Assert.NotNull(block);
        Assert.NotNull(preferred);
        Assert.Contains("screen_compose", preferred);
        Assert.DoesNotContain("stale_ghost_tool", preferred);
        Assert.DoesNotContain("screen_read", preferred);
        Assert.Contains("Tools: screen_compose", block, StringComparison.Ordinal);
        Assert.DoesNotContain("stale_ghost_tool", block, StringComparison.Ordinal);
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
