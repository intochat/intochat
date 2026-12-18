using System.Runtime.CompilerServices;
using DigitalBrain.UI;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Flutter.Screens;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Agents;

public sealed class VibeOsCalcAndToolRecoveryFacts
{
    private static readonly ChatOptions OptionsWithOneTool = new()
    {
        Tools = [AIFunctionFactory.Create(() => "ok", "screen_compose", "Compose screen")],
    };

    [Fact]
    public async Task ToolCallRecoveryChatClient_RecoversFencedJsonAndSuppressesRawText()
    {
        var inner = new StubChatClient(
            "```json\n{\"name\":\"screen_compose\",\"arguments\":{\"screenId\":\"calc\"}}\n```");
        using var client = new ToolCallRecoveryChatClient(inner);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Vibe a calculator")],
            OptionsWithOneTool,
            TestContext.Current.CancellationToken);

        var msg = Assert.Single(response.Messages);
        var call = Assert.Single(msg.Contents.OfType<FunctionCallContent>());
        Assert.Equal("screen_compose", call.Name);
        Assert.DoesNotContain("```json", response.Text, StringComparison.Ordinal);
        Assert.Empty(msg.Contents.OfType<TextContent>());
    }

    [Fact]
    public async Task ToolCallRecoveryChatClient_RecoversXmlToolCallInStreaming()
    {
        var inner = new StubChatClient(
            "<tool_call>{\"name\":\"screen_compose\",\"arguments\":{\"screenId\":\"calc\"}}</tool_call>");
        using var client = new ToolCallRecoveryChatClient(inner);

        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Vibe a calculator")],
            OptionsWithOneTool,
            TestContext.Current.CancellationToken))
        {
            updates.Add(u);
        }

        var calls = updates.SelectMany(static u => u.Contents.OfType<FunctionCallContent>()).ToList();
        var call = Assert.Single(calls);
        Assert.Equal("screen_compose", call.Name);
        Assert.DoesNotContain("<tool_call>", string.Concat(updates.Select(static u => u.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void LlamaCppModels_PinsChatTemplateForQwen25Coder()
    {
        var hw = new Hardware(64L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, [Accelerator.Cpu, Accelerator.Cuda]);

        var args = LlamaCppModels.BuildServerArguments(
            LlamaCppModels.Qwen25Coder14BUncensored,
            "qwen25.gguf",
            null,
            8080,
            16_384,
            hw);

        var idx = Array.IndexOf(args, "--chat-template");
        Assert.True(idx >= 0 && idx + 1 < args.Length);
        Assert.Equal("chatml", args[idx + 1]);
    }

    [Fact]
    public void AgentToolSet_PinsCoreScreenToolsAndCapsLocalModelAt12()
    {
        var coreProps = new AdditionalPropertiesDictionary { [AgentToolSet.CoreToolProperty] = true };
        var tools = new List<AIFunction>
        {
            AIFunctionFactory.Create(() => "ok", new AIFunctionFactoryOptions
            {
                Name = AgentToolSet.ScreenComposeName,
                Description = "Compose VibeOS screen",
                AdditionalProperties = coreProps,
            }),
        };

        for (var i = 0; i < 25; i++)
        {
            tools.Add(AIFunctionFactory.Create(() => "ok", $"extra_tool_{i}", $"Extra tool {i} for calculator"));
        }

        var selected = AgentToolSet.SelectInitial(
            tools,
            "Vibe a calculator",
            fastPath: null,
            hasMetaDiscovery: true,
            preferredToolNames: null,
            maxActiveTools: AgentToolSet.LocalModelMaxActiveTools);

        Assert.True(selected.Count <= AgentToolSet.LocalModelMaxActiveTools);
        Assert.Contains(selected, static t => t.Name == AgentToolSet.ScreenComposeName);
    }

    [Fact]
    public void DynamicScreenNeuron_CalcReducerAndRowGridRenderWorkLiveOnTurnOne()
    {
        var displayComponent = IntoChat.OS.UI.DesignComponentCatalog.RuntimeAllowedComponents
            .First(static c => c.StartsWith("Display/", StringComparison.Ordinal));

        var spec = new ComposedViewSpec(
            ScreenId: "calc",
            Title: "Calculator",
            Nodes:
            [
                new ComposedNodeSpec("display", displayComponent, "Display", Value: "0"),
                new ComposedNodeSpec("b7", "Control/Button", "7", Value: "7", ActionKey: "digit", RowGroup: "r1"),
                new ComposedNodeSpec("b5", "Control/Button", "5", Value: "5", ActionKey: "digit", RowGroup: "r1"),
                new ComposedNodeSpec("bplus", "Control/Button", "+", Value: "+", ActionKey: "op", RowGroup: "r2"),
                new ComposedNodeSpec("beq", "Control/Button", "=", Value: "=", ActionKey: "eq", RowGroup: "r2"),
                new ComposedNodeSpec("bclr", "Control/Button", "C", Value: "C", ActionKey: "clr", RowGroup: "r2"),
            ],
            Actions:
            [
                new ActionBinding("digit", "screen.dynamic", "calc.digit", Consented: true),
                new ActionBinding("op", "screen.dynamic", "calc.op", Consented: true),
                new ActionBinding("eq", "screen.dynamic", "calc.equals", Consented: true),
                new ActionBinding("clr", "screen.dynamic", "calc.clear", Consented: true),
            ]);

        Assert.Empty(DynamicScreenGate.Validate(spec));

        var state = new DynamicScreenState(spec, Generation: 1, Values: new Dictionary<string, string> { ["display"] = "0" });
        state = DynamicScreenNeuron.ApplyReducer(state, spec.Actions[0], "7");
        state = DynamicScreenNeuron.ApplyReducer(state, spec.Actions[1], "+");
        state = DynamicScreenNeuron.ApplyReducer(state, spec.Actions[0], "5");
        state = DynamicScreenNeuron.ApplyReducer(state, spec.Actions[2], "=");
        Assert.Equal("12", state.Values!["display"]);

        var view = DynamicScreenNeuron.RenderView(state);
        var rootCol = Assert.IsType<Column>(view.Root);
        Assert.Contains(rootCol.Children, static n => n is Row);
        Assert.Contains(rootCol.Children.OfType<Text>(), static t => t.Value.Contains("12", StringComparison.Ordinal));

        state = DynamicScreenNeuron.ApplyReducer(state, spec.Actions[3], "C");
        Assert.Equal("0", state.Values!["display"]);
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
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            for (var i = 0; i < replyText.Length; i += 8)
            {
                var chunk = replyText.Substring(i, Math.Min(8, replyText.Length - i));
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
