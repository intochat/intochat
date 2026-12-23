using IntoChat.Host.Execution;
using IntoChat.Modules.AI.Models.Cli;
using Microsoft.Extensions.AI;

namespace IntoChat.Tests.Unit.Modules.AI.Agents;

public sealed class AntigravityChatClientFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AntigravityCliClientDelegatesPromptParsesJsonAndUsage()
    {
        HostProcessRequest? captured = null;
        using var client = new CliChatClient(
            CliSpecs.Antigravity,
            "neon",
            "low",
            processRunner: (req, _) =>
            {
                captured = req;
                return Task.FromResult(new HostProcessResult(
                    0,
                    "{\"result\":\"Hello from agy\",\"conversation_id\":\"conv-42\",\"usage\":{\"input_tokens\":10,\"output_tokens\":5,\"total_tokens\":15}}",
                    string.Empty));
            },
            executableResolver: static name => name);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: Ct);

        Assert.NotNull(captured);
        Assert.Equal("agy", captured.FileName);
        Assert.NotNull(captured.Arguments);
        Assert.Contains("gemini-4-neon-low", captured.Arguments!);
        Assert.Equal("Hello from agy", response.Text);
        Assert.Equal(15, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public async Task AntigravityCliClientUsesStdinForLargePromptsAndResumesConversation()
    {
        var requests = new List<HostProcessRequest>();
        using var client = new CliChatClient(
            CliSpecs.Antigravity,
            "gemini-4-neon-low",
            "low",
            processRunner: (req, _) =>
            {
                requests.Add(req);
                return Task.FromResult(new HostProcessResult(
                    0,
                    "{\"event\":\"result\",\"result\":{\"result\":\"ok\",\"conversation_id\":\"conv-99\"}}",
                    string.Empty));
            },
            executableResolver: static name => name);

        var huge = new string('x', CliSpecs.MaxInlinePromptChars + 100);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, huge)], cancellationToken: Ct);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "next")], cancellationToken: Ct);

        Assert.Equal(2, requests.Count);
        Assert.NotNull(requests[0].StandardInput);
        Assert.NotNull(requests[1].Arguments);
        Assert.Contains("--conversation", requests[1].Arguments!);
        Assert.Contains("conv-99", requests[1].Arguments!);
    }

    [Fact]
    public async Task AntigravityCliClientThrowsOnNonZeroExitCode()
    {
        using var client = new CliChatClient(
            CliSpecs.Antigravity,
            "gemini-4-carbon-low",
            processRunner: (_, _) => Task.FromResult(new HostProcessResult(1, string.Empty, "boom")),
            executableResolver: static name => name);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: Ct));
    }
}
