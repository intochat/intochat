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
    public async Task GetStreamingResponseAsync_RetryRecoversValidToolCallWithoutConcatenatingAttemptOneText()
    {
        var inner = new FakeChatClient(
            "Let me open that for you.\n```json\n{\"name\":\"ui_screens_open\",\"arguments\":{\"screen\":\"calc\"}}\n```",
            "```json\n{\"name\":\"screen_compose\",\"arguments\":{\"title\":\"Vibe Calculator\"}}\n```");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string title) => title, name: "screen_compose")],
        };

        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "build a Vibe Calculator and open it")], options, Ct))
        {
            updates.Add(u);
        }

        Assert.Equal(2, inner.CallCount);
        var call = Assert.Single(updates.SelectMany(static u => u.Contents.OfType<FunctionCallContent>()));
        Assert.Equal("screen_compose", call.Name);
        var combinedText = string.Concat(updates.Select(static u => u.Text));
        Assert.DoesNotContain("Let me open that for you.", combinedText, StringComparison.Ordinal);
        Assert.DoesNotContain("```json", combinedText, StringComparison.Ordinal);
        Assert.DoesNotContain("ui_screens_open", combinedText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStreamingResponseAsync_StripsRemainingUnmountedPseudoCallBlocksAfterRetry()
    {
        var inner = new FakeChatClient(
            "```sh\nui_screens_act(action=\"open\")\n```",
            "Opening the calculator now.\n```json\n{\"name\":\"ui_screens_open\",\"arguments\":{\"id\":\"calc\"}}\n```");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string title) => title, name: "screen_compose")],
        };

        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "build a Vibe Calculator and open it")], options, Ct))
        {
            updates.Add(u);
        }

        Assert.Equal(2, inner.CallCount);
        var combinedText = string.Concat(updates.Select(static u => u.Text));
        Assert.Contains("Opening the calculator now.", combinedText, StringComparison.Ordinal);
        Assert.DoesNotContain("```json", combinedText, StringComparison.Ordinal);
        Assert.DoesNotContain("ui_screens_open", combinedText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetResponseAsync_RetriesOnBareToolsSearchEmissionAndNeverReturnsVerbatim()
    {
        var inner = new FakeChatClient(
            "tools_search",
            "<tool_call>{\"name\":\"screen_compose\",\"arguments\":{\"title\":\"Vibe Calculator\"}}</tool_call>");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools =
            [
                AIFunctionFactory.Create((string title) => title, name: "screen_compose"),
                AIFunctionFactory.Create((string query) => query, name: "tools_search"),
            ],
        };

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Create a calculator app called vibe calculatro")], options, Ct);

        Assert.Equal(2, inner.CallCount);
        var msg = Assert.Single(response.Messages);
        var call = Assert.Single(msg.Contents.OfType<FunctionCallContent>());
        Assert.Equal("screen_compose", call.Name);
        Assert.DoesNotContain("tools_search", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStreamingResponseAsync_StripsBareToolsSearchIfRetryAlsoEmitsBareName()
    {
        var inner = new FakeChatClient("tools_search", "`tools_search`");

        var client = new ToolCallRecoveryChatClient(inner);
        var options = new ChatOptions
        {
            Tools =
            [
                AIFunctionFactory.Create((string title) => title, name: "screen_compose"),
                AIFunctionFactory.Create((string query) => query, name: "tools_search"),
            ],
        };

        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Create a calculator app called vibe calculatro")], options, Ct))
        {
            updates.Add(u);
        }

        Assert.Equal(2, inner.CallCount);
        var combinedText = string.Concat(updates.Select(static u => u.Text));
        Assert.DoesNotContain("tools_search", combinedText, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentToolSet_CapForLocalModel_AlwaysPreservesScreenComposeInTierZero()
    {
        var coreProps = new AdditionalPropertiesDictionary { [IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.CoreToolProperty] = true };
        var activeTools = new List<AITool>();
        for (var i = 0; i < 15; i++)
        {
            activeTools.Add(AIFunctionFactory.Create(
                (string x) => x,
                new AIFunctionFactoryOptions { Name = $"core_tool_{i:D2}", AdditionalProperties = coreProps }));
        }

        activeTools.Add(AIFunctionFactory.Create(
            (string specJson) => specJson,
            new AIFunctionFactoryOptions { Name = IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.ScreenComposeName, AdditionalProperties = coreProps }));
        activeTools.Add(AIFunctionFactory.Create(
            (string query) => query,
            new AIFunctionFactoryOptions { Name = IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.ToolsSearchName, AdditionalProperties = coreProps }));

        IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.CapForLocalModel(activeTools, fastPath: null);

        Assert.True(activeTools.Count <= IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.LocalModelMaxActiveTools);
        Assert.Contains(activeTools.OfType<AIFunction>(), static t => t.Name == IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.ScreenComposeName);
        Assert.Contains(activeTools.OfType<AIFunction>(), static t => t.Name == IntoChat.OS.Modules.AI.Agents.Tools.AgentToolSet.ToolsSearchName);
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
