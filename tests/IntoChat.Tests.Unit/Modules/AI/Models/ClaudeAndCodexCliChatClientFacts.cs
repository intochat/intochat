using IntoChat.Host.Execution;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Models.Cli;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Tests.Unit.Modules.AI.Models;

public sealed class ClaudeAndCodexCliChatClientFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ProviderTableIncludesClaudeCliAndCodexCliWithoutOpenCode()
    {
        Assert.True(Enum.IsDefined(AiProvider.ClaudeCli));
        Assert.True(Enum.IsDefined(AiProvider.CodexCli));
        Assert.DoesNotContain(Enum.GetNames<AiProvider>(), static n => n.Contains("OpenCode", StringComparison.OrdinalIgnoreCase));

        var claude = ProviderTable.Get(AiProvider.ClaudeCli);
        var codex = ProviderTable.Get(AiProvider.CodexCli);
        Assert.NotNull(claude);
        Assert.NotNull(codex);
        Assert.Equal(ModelSection.Agent, claude!.Section);
        Assert.Equal(ModelSection.Agent, codex!.Section);
        Assert.False(claude.RequiresApiKey);
        Assert.False(codex.RequiresApiKey);
    }

    [Fact]
    public async Task ClaudeCliChatClientDelegatesPromptParsesJsonAndRecoversToolCalls()
    {
        HostProcessRequest? captured = null;
        var json = """{"result":"<tool_call>{\"name\":\"fs_read\",\"arguments\":{\"path\":\"a.cs\"}}</tool_call>","session_id":"sess-42","usage":{"input_tokens":12,"cache_read_input_tokens":8,"output_tokens":6}}""";
        using var inner = new CliChatClient(
            CliSpecs.Claude,
            "claude-sonnet-4-6",
            "medium",
            processRunner: (req, _) =>
            {
                captured = req;
                return Task.FromResult(new HostProcessResult(0, json, string.Empty));
            },
            executableResolver: static name => name);
        using var client = new ToolCallRecoveryChatClient(inner);

        var tool = AIFunctionFactory.Create((string path) => path, "fs_read", "Read a file");
        var resp = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Read a.cs")], new ChatOptions { Tools = [tool] }, Ct);

        Assert.NotNull(captured);
        Assert.Equal("claude", captured!.FileName);
        Assert.Contains("--output-format", captured.Arguments!);
        Assert.Contains("json", captured.Arguments!);
        Assert.Equal(ChatFinishReason.ToolCalls, resp.FinishReason);
        var call = Assert.Single(resp.Messages[0].Contents.OfType<FunctionCallContent>());
        Assert.Equal("fs_read", call.Name);
        Assert.Equal(20, resp.Usage!.InputTokenCount);
        Assert.Equal(6, resp.Usage.OutputTokenCount);
    }

    [Fact]
    public async Task ClaudeCliChatClientUsesStdinForLargePromptsAndResumesWarmSession()
    {
        var requests = new List<HostProcessRequest>();
        using var client = new CliChatClient(
            CliSpecs.Claude,
            "claude-sonnet-4-6",
            processRunner: (req, _) =>
            {
                requests.Add(req);
                return Task.FromResult(new HostProcessResult(0, """{"result":"ok","session_id":"s-1"}""", string.Empty));
            },
            executableResolver: static name => name);

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], cancellationToken: Ct);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, new string('x', 9_000))], cancellationToken: Ct);

        Assert.Equal(2, requests.Count);
        Assert.Null(requests[0].StandardInput);
        Assert.NotNull(requests[1].StandardInput);
        Assert.Contains("--resume", requests[1].Arguments!);
        Assert.Contains("s-1", requests[1].Arguments!);
    }

    [Fact]
    public async Task CodexCliChatClientParsesJsonlEvents()
    {
        HostProcessRequest? captured = null;
        var jsonl = string.Join('\n',
            """{"type":"thread.started","thread_id":"thr-99"}""",
            """{"type":"item.completed","item":{"type":"agent_message","text":"Done from Codex"}}""",
            """{"type":"turn.completed","usage":{"input_tokens":30,"cached_input_tokens":10,"output_tokens":15}}""");
        using var client = new CliChatClient(
            CliSpecs.Codex,
            "o4-mini", "low", workingDirectory: @"E:\repo",
            processRunner: (req, _) => { captured = req; return Task.FromResult(new HostProcessResult(0, jsonl, string.Empty)); },
            executableResolver: static name => name);

        var resp = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Summarize")], cancellationToken: Ct);

        Assert.NotNull(captured);
        Assert.Equal("codex", captured!.FileName);
        Assert.Contains("exec", captured.Arguments!);
        Assert.Contains("--json", captured.Arguments!);
        Assert.Equal("Done from Codex", resp.Text);
        Assert.Equal(40, resp.Usage!.InputTokenCount);
        Assert.Equal(15, resp.Usage.OutputTokenCount);
    }

    [Fact]
    public async Task CodexCliChatClientThrowsOnNonZeroExit()
    {
        using var failing = new CliChatClient(
            CliSpecs.Codex,
            processRunner: static (_, _) => Task.FromResult(new HostProcessResult(2, string.Empty, "codex login required")),
            executableResolver: static name => name);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: Ct));
        Assert.Contains("codex login required", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProviderClientBuilderWiresClaudeCliAndCodexCliClients()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IOptionsMonitor<AIOptions>>(new StaticOptionsMonitor<AIOptions>(new AIOptions()));
        await using var sp = services.BuildServiceProvider();
        var builder = new ProviderClientBuilder(sp, sp.GetRequiredService<IOptionsMonitor<AIOptions>>(), new LocalRuntimeInventory(sp));

        var claudeResolved = MakeResolved(AiProvider.ClaudeCli, "claude-sonnet-4-6");
        var codexResolved = MakeResolved(AiProvider.CodexCli, "codex-cli");
        using var claudeClient = await builder.CreateChatClientAsync(null, claudeResolved, Ct);
        using var codexClient = await builder.CreateChatClientAsync(null, codexResolved, Ct);

        Assert.Equal("ClaudeCli", claudeClient.GetService<ChatClientMetadata>()?.ProviderName);
        Assert.Equal("CodexCli", codexClient.GetService<ChatClientMetadata>()?.ProviderName);
    }

    [Fact]
    public void CloudRegistriesAndAvailabilityIncludeClaudeCliAndCodexCli()
    {
        Assert.True(ProviderFactoryRegistry.Supports(AiProvider.ClaudeCli));
        Assert.True(ProviderFactoryRegistry.Supports(AiProvider.CodexCli));
        Assert.Contains(AiProvider.ClaudeCli, LocalRuntimeInventory.CloudChatProviders);
        Assert.Contains(AiProvider.CodexCli, LocalRuntimeInventory.CloudChatProviders);
        Assert.True(LocalRuntimeInventory.IsCloudChatProvider(AiProvider.ClaudeCli));
        Assert.True(LocalRuntimeInventory.IsCloudChatProvider(AiProvider.CodexCli));

        var claudeCard = new ModelCard(new("claude-sonnet-4-6"), AiProvider.ClaudeCli, "Claude", "Claude", Where.Cloud, Abilities.Text, Tier.Deep);
        var codexCard = new ModelCard(new("gpt-5.4"), AiProvider.CodexCli, "Codex", "Codex", Where.Cloud, Abilities.Text, Tier.Deep);
        var readiness = new ProviderReadiness([AiProvider.ClaudeCli], TypeSafeReady: false, HasHostChatClient: false);
        var local = new LocalRuntimeSnapshot([], System.Collections.Immutable.ImmutableDictionary<string, InstalledLocalModel>.Empty, System.Collections.Immutable.ImmutableDictionary<AiProvider, ProviderProbeState>.Empty);

        Assert.True(ModelAvailabilityEvaluator.CheckCardAvailability(claudeCard, new AIOptions(), local, readiness).Ready);
        Assert.False(ModelAvailabilityEvaluator.CheckCardAvailability(codexCard, new AIOptions(), local, readiness).Ready);
        Assert.Contains(KnownModels.All, static c => c.Provider == AiProvider.ClaudeCli);
        Assert.Contains(KnownModels.All, static c => c.Provider == AiProvider.CodexCli);
    }

    [Fact]
    public async Task CliProvidersRespectNoConfiguredTestCredentials()
    {
        var unconfigured = new UnconfiguredStubCredentials();
        Assert.False(await ProviderFactoryRegistry.IsConfiguredAsync(AiProvider.Antigravity, new AIOptions(), unconfigured, Ct));
        Assert.False(await ProviderFactoryRegistry.IsConfiguredAsync(AiProvider.ClaudeCli, new AIOptions(), unconfigured, Ct));
        Assert.False(await ProviderFactoryRegistry.IsConfiguredAsync(AiProvider.CodexCli, new AIOptions(), unconfigured, Ct));
    }

    private sealed class UnconfiguredStubCredentials : IntoChat.Modules.AI.IAiCredentials
    {
        public Task<IntoChat.Capabilities.Connections.Integrations.IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntoChat.Capabilities.Connections.Integrations.IntegrationSnapshot { IntegrationId = integrationId, Status = IntoChat.Capabilities.Connections.Integrations.IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<IntoChat.Capabilities.Connections.Integrations.ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private static ResolvedModel MakeResolved(AiProvider provider, string model)
    {
        var draft = new ResolvedModel(provider, model, $"cli://{provider.ToString().ToLowerInvariant()}", null, string.Empty, Abilities.Text | Abilities.Tools, null, null);
        return draft with { Revision = ModelPolicyTables.ComputeRevision(draft) };
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;
        public T Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
