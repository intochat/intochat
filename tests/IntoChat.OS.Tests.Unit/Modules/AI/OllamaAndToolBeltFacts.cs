using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Devices.Runtimes.Ollama;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class OllamaAndToolBeltFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SplitStatic_StripsExplicitThinkAndOrphanClosingThinkIntoReasoning()
    {
        var (r1, v1) = OllamaReasoningStreamFilter.SplitStatic("<think>Step 1\nStep 2</think>\nFinal English answer.");
        Assert.Equal("Step 1\nStep 2", r1);
        Assert.Equal("Final English answer.", v1);

        var abliterated = "样例的思考过程：\nOkay, the user wants to inspect the binary.\n</think>\n\nHere is the binary inspection result.";
        var (r2, v2) = OllamaReasoningStreamFilter.SplitStatic(abliterated);
        Assert.Contains("样例的思考过程", r2, StringComparison.Ordinal);
        Assert.DoesNotContain("</think>", v2, StringComparison.Ordinal);
        Assert.Equal("Here is the binary inspection result.", v2);
    }

    [Fact]
    public async Task StreamingFilter_NeverEmitsRawThinkTagsInVisibleTextContent()
    {
        var chunks = new[]
        {
            "样例的思考过程：\nOkay, let's check ",
            "the session_id format.\n</th",
            "ink>\n\nStatus: session ",
            "is healthy.",
        };
        using var client = new OllamaReasoningStreamFilter(new ChunkedFakeChatClient(chunks));
        var visible = new List<string>();
        var reasoning = new List<string>();

        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "So whats the status?")], cancellationToken: Ct))
        {
            foreach (var c in update.Contents)
            {
                if (c is TextContent tc) { visible.Add(tc.Text); }
                else if (c is TextReasoningContent trc) { reasoning.Add(trc.Text); }
            }
        }

        var fullVisible = string.Concat(visible);
        var fullReasoning = string.Concat(reasoning);
        Assert.Equal("Status: session is healthy.", fullVisible);
        Assert.DoesNotContain("</think>", fullVisible, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("session_id", fullReasoning, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolBelt_Caps70ToolsTo12AndPreservesStickyLruTools()
    {
        var conv = "owner/conversation/conversations/toolbelt-test";
        ToolBelt.RecordUsed(conv, "mcp_tool_42");
        var tools = new List<AITool>();
        tools.Add(AIFunctionFactory.Create(() => "ok", AgentToolSet.ToolsSearchName));
        for (var i = 0; i < 70; i++)
        {
            var name = $"mcp_tool_{i:00}";
            tools.Add(AIFunctionFactory.Create(() => "ok", name));
        }

        ToolBelt.EnforceCap(tools, conv, fastPath: null, preferredToolNames: ["mcp_tool_55"], maxTools: 12);
        Assert.Equal(12, tools.Count);
        var names = tools.OfType<AIFunction>().Select(static f => f.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(AgentToolSet.ToolsSearchName, names);
        Assert.Contains("mcp_tool_42", names);
        Assert.Contains("mcp_tool_55", names);
    }

    private sealed class ChunkedFakeChatClient(string[] chunks) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(chunks))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var chunk in chunks)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
