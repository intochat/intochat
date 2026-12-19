using System.ComponentModel;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.GeminiCli;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class GeminiCliChatClientFacts
{
    [Fact]
    public void BuildPromptReturnsDirectTextForSingleUserMessage()
    {
        var prompt = GeminiCliChatClient.BuildPrompt([new ChatMessage(ChatRole.User, "  Hello Gemini  ")], options: null);

        Assert.Equal("Hello Gemini", prompt);
    }

    [Fact]
    public void BuildPromptIncludesSystemInstructionsAndConversationTurns()
    {
        var messages = new[]
        {
            new ChatMessage(ChatRole.System, "Be concise."),
            new ChatMessage(ChatRole.User, "Hi"),
            new ChatMessage(ChatRole.Assistant, "Hello!"),
            new ChatMessage(ChatRole.User, "Summarize"),
        };
        var options = new ChatOptions { Instructions = "Answer in English." };

        var prompt = GeminiCliChatClient.BuildPrompt(messages, options);

        Assert.Contains("System instructions:", prompt);
        Assert.Contains("Answer in English.", prompt);
        Assert.Contains("Be concise.", prompt);
        Assert.Contains("User: Hi", prompt);
        Assert.Contains("Assistant: Hello!", prompt);
        Assert.Contains("User: Summarize", prompt);
    }

    [Theory]
    [InlineData("gemini-cli/auto", null)]
    [InlineData("auto", null)]
    [InlineData("gemini-cli", null)]
    [InlineData("gemini-cli/gemini-2.5-pro", "gemini-2.5-pro")]
    [InlineData("gemini-2.5-flash", "gemini-2.5-flash")]
    public void NormalizeModelIdStripsPrefixAndAutoSentinel(string input, string? expected)
    {
        Assert.Equal(expected, GeminiCliChatClient.NormalizeModelId(input));
    }

    [Fact]
    public async Task GetResponseAsyncParsesJsonResponseAndUsage()
    {
        HostProcessRequest? captured = null;
        const string json = """{"session_id":"sess-123","response":"OK","stats":{"models":{"gemini-2.5-pro":{"tokens":{"prompt":12,"candidates":4,"total":16}}}}}""";
        using var client = new GeminiCliChatClient(
            defaultModel: "gemini-cli/gemini-2.5-pro",
            processRunner: (req, _) => { captured = req; return Task.FromResult(new HostProcessResult(0, json, string.Empty)); });

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Reply OK")], cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(captured);
        Assert.Contains("--skip-trust", captured!.Arguments!);
        Assert.Contains("json", captured.Arguments!);
        Assert.Contains("gemini-2.5-pro", captured.Arguments!);
        Assert.Equal("OK", response.Text);
        Assert.Equal("sess-123", response.ResponseId);
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
        Assert.Equal(12, response.Usage?.InputTokenCount);
        Assert.Equal(4, response.Usage?.OutputTokenCount);
        Assert.Equal(16, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public async Task GetStreamingResponseAsyncStreamsNdjsonUpdatesAndUsage()
    {
        using var client = new GeminiCliChatClient(
            defaultModel: "gemini-cli/auto",
            processRunner: (req, _) =>
            {
                req.OnOutputLine?.Invoke("""{"type":"init","session_id":"s-1","model":"gemini-2.5-pro"}""");
                req.OnOutputLine?.Invoke("""{"type":"message","role":"assistant","content":"Hello ","delta":true}""");
                req.OnOutputLine?.Invoke("""{"type":"message","role":"assistant","content":"world!","delta":true}""");
                req.OnOutputLine?.Invoke("""{"type":"result","status":"success","stats":{"input_tokens":10,"output_tokens":5,"total_tokens":15}}""");
                return Task.FromResult(new HostProcessResult(0, string.Empty, string.Empty));
            });

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Say hello")], cancellationToken: TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        Assert.Equal(3, updates.Count);
        Assert.Equal("Hello ", updates[0].Text);
        Assert.Equal("world!", updates[1].Text);
        Assert.Equal(ChatFinishReason.Stop, updates[2].FinishReason);
        var usage = Assert.Single(updates[2].Contents.OfType<UsageContent>());
        Assert.Equal(10, usage.Details.InputTokenCount);
        Assert.Equal(5, usage.Details.OutputTokenCount);
        Assert.Equal(15, usage.Details.TotalTokenCount);
    }

    [Fact]
    public async Task GetResponseAsyncThrowsClearErrorOnNonZeroExitCode()
    {
        using var client = new GeminiCliChatClient(
            processRunner: (_, _) => Task.FromResult(new HostProcessResult(1, string.Empty, "Not authenticated. Run gemini login.")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("exited with code 1", ex.Message);
        Assert.Contains("Not authenticated", ex.Message);
    }

    [Fact]
    public async Task GetResponseAsyncThrowsClearErrorWhenExecutableMissing()
    {
        using var client = new GeminiCliChatClient(
            executableName: "nonexistent-gemini-cli",
            processRunner: (_, _) => throw new Win32Exception(2, "The system cannot find the file specified."));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("nonexistent-gemini-cli", ex.Message);
        Assert.Contains("was not found", ex.Message);
    }

    [Fact]
    public async Task GetResponseAsyncPropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var client = new GeminiCliChatClient(
            processRunner: (_, ct) => Task.FromCanceled<HostProcessResult>(ct));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: cts.Token));
    }

    [Fact]
    public void ProviderRegistryAndCatalogIncludeGeminiCli()
    {
        Assert.True(ProviderFactoryRegistry.Supports(AiProvider.GeminiCli));
        Assert.True(LocalRuntimeInventory.IsCloudChatProvider(AiProvider.GeminiCli));
        Assert.Equal(AiProvider.GeminiCli, KnownModels.GeminiCliAuto.Provider);
        Assert.Equal("gemini-cli/auto", KnownModels.GeminiCliAuto.Id.Value);
    }
}
