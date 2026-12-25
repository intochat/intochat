using System.Runtime.CompilerServices;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Devices.Runtimes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class Wave2AiFabricFacts
{
    [Fact]
    public void GeminiCli_IsRegisteredInKnownModelsAndProviderTable()
    {
        var providerInfo = ProviderTable.Get(AiProvider.GeminiCli);
        Assert.NotNull(providerInfo);
        Assert.Equal(ModelSection.Agent, providerInfo.Section);
        Assert.False(providerInfo.RequiresApiKey);

        Assert.Equal(KnownModels.GeminiCliPro, KnownModels.Find("gemini-cli"));
        Assert.Equal(KnownModels.GeminiCliPro, KnownModels.Find("gemini-2.5-pro"));
        Assert.Equal(KnownModels.GeminiCliFlash, KnownModels.Find("gemini-2.5-flash"));
    }

    [Fact]
    public async Task CliSubscription_WithToolCallRecoveryAndFunctionInvoking_CompletesMultiTurnRoundtrip()
    {
        var env = new FakeCliToolEnvironment(installedBinaries: ["gemini"]);
        var discovery = new CliToolDiscovery(env);
        Assert.True(discovery.Probe(AiProvider.GeminiCli).IsInstalled);

        var runner = new ScriptedCliProcessRunner(
            "<tool_call>{\"name\":\"get_weather\",\"arguments\":{\"city\":\"Seattle\"}}</tool_call>",
            "The weather in Seattle is Sunny 72F.");
        var resolver = new VaultCredentialResolver(new ConfigurationBuilder().Build(), allowEnvironmentFallback: false);
        var factory = new ModelClientFactory(resolver, runner, discovery);
        using var recovered = await factory.CreateAsync(KnownModels.GeminiCliPro, null, TestContext.Current.CancellationToken);
        using var client = new FunctionInvokingChatClient(recovered);

        var toolInvoked = false;
        var weatherTool = AIFunctionFactory.Create((string city) =>
        {
            toolInvoked = true;
            return $"Sunny 72F in {city}";
        }, "get_weather", "Gets weather for a city.");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "What is the weather in Seattle?")],
            new ChatOptions { Tools = [weatherTool] },
            TestContext.Current.CancellationToken);

        Assert.True(toolInvoked);
        Assert.Equal(2, runner.CallCount);
        Assert.Contains("Sunny 72F", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelRoleClients_ExplicitSelection_ResolvesGeminiCliOllamaAndByok()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Software:intochat:assistant:Providers:OpenAI:ApiKey"] = "sk-test-1234",
            })
            .Build();
        var resolver = new VaultCredentialResolver(config, allowEnvironmentFallback: false);
        var discovery = new CliToolDiscovery(new FakeCliToolEnvironment(["gemini"]));
        var runner = new ScriptedCliProcessRunner("ok");
        var factory = new ModelClientFactory(resolver, runner, discovery);
        var roleClients = new ModelRoleClients(factory, discovery);
        var ct = TestContext.Current.CancellationToken;

        using var gemini = await roleClients.ResolveAsync(null, ModelRole.Chat, new(new("gemini-cli")), ct);
        Assert.Equal(AiProvider.GeminiCli, gemini.Model.Provider);

        using var ollama = await roleClients.ResolveAsync(null, ModelRole.Chat, new(new("ollama")), ct);
        Assert.Equal(AiProvider.Ollama, ollama.Model.Provider);

        using var byok = await roleClients.ResolveAsync(null, ModelRole.Chat, new(new("openai:gpt-4o-mini")), ct);
        Assert.Equal(AiProvider.OpenAI, byok.Model.Provider);
        Assert.Equal("gpt-4o-mini", byok.Model.Model);
    }

    [Fact]
    public async Task DeviceFailoverChatClient_FailsOverToCloudOnDeviceUnavailable()
    {
        var resolver = new VaultCredentialResolver(new ConfigurationBuilder().Build(), allowEnvironmentFallback: false);
        var discovery = new CliToolDiscovery(new FakeCliToolEnvironment(["gemini"]));
        var runner = new ScriptedCliProcessRunner("cloud-fallback-ok");
        var factory = new ModelClientFactory(
            resolver,
            runner,
            discovery,
            ensureLlamaCppEndpoint: (_, _) => throw new DeviceUnavailableException("Local GPU offline"));

        using var client = await factory.CreateAsync(KnownModels.Qwen25Coder14BUncensored, null, TestContext.Current.CancellationToken);
        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("cloud-fallback-ok", response.Text);
    }

    [Fact]
    public void VerifiedAssetDownloader_EnsureDiskHeadroom_Enforces115Percent()
    {
        const long expected = 1_000_000L;
        Assert.Throws<IOException>(() =>
            VerifiedAssetDownloader.EnsureDiskHeadroom("model.gguf", expected, 0, _ => 1_149_999L));

        VerifiedAssetDownloader.EnsureDiskHeadroom("model.gguf", expected, 0, _ => 1_150_000L);
    }

    private sealed class FakeCliToolEnvironment(IEnumerable<string> installedBinaries) : ICliToolEnvironment
    {
        private readonly HashSet<string> _bins = new(installedBinaries, StringComparer.OrdinalIgnoreCase);

        public bool IsWindows => false;
        public string? GetEnvironmentVariable(string name) => name == "PATH" ? "/usr/local/bin" : null;
        public string GetUserProfileDirectory() => "/home/test";
        public bool FileExists(string path) => _bins.Contains(Path.GetFileName(path));
        public bool DirectoryExists(string path) => true;
    }

    private sealed class ScriptedCliProcessRunner(params string[] responses) : ICliProcessRunner
    {
        private int _index;
        public int CallCount => _index;

        public async IAsyncEnumerable<string> StreamAsync(
            CliProcessRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            var idx = Interlocked.Increment(ref _index) - 1;
            yield return idx < responses.Length ? responses[idx] : string.Empty;
        }
    }
}
