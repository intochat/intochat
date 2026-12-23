using System.Runtime.CompilerServices;
using IntoChat.UI;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.Devices.Runtimes.LlamaCpp;
using Microsoft.Extensions.AI;

namespace IntoChat.Tests.Unit.Modules.AI.Agents;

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

        Assert.Contains("--jinja", args);
        Assert.DoesNotContain("--chat-template", args);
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
