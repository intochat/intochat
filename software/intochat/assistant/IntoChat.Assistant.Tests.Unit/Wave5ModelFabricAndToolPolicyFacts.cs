using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.AI.Agents;
using IntoChat.AI.Agents.Tools;
using IntoChat.AI.Models;
using IntoChat.Assistant;
using IntoChat.Devices;
using IntoChat.Devices.Link;
using IntoChat.Devices.Runtimes;
using IntoChat.Devices.Runtimes.LlamaCpp;
using IntoChat.Devices.Runtimes.SherpaOnnx;
using IntoChat.Neurons;
using IntoChat.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class Wave5ModelFabricAndToolPolicyFacts
{
    [Fact]
    public void ProviderTable_IncludesIntoChatCloudProHost()
    {
        var host = Assert.Single(ProviderTable.All, static p => p.Id == AiProvider.Host);
        Assert.Equal("IntoChat Cloud Pro", host.DisplayName);
        Assert.Equal(ModelSection.Cloud, host.Section);
        Assert.Equal(AiProvider.Host, KnownModels.CloudProDefault.Provider);
        Assert.Equal("intochat-cloud-pro", KnownModels.CloudProDefault.Id.Value);
    }

    [Fact]
    public async Task VaultCredentialResolver_ResolvesHostFromDeviceLink()
    {
        var ct = TestContext.Current.CancellationToken;
        var resolver = new VaultCredentialResolver(
            new ConfigurationBuilder().Build(),
            allowEnvironmentFallback: false,
            deviceLink: new FakeDeviceLinkCredentialsProvider("https://cloud.intochat.test", "machine-jwt-token"));

        var creds = await resolver.ResolveAsync(null, AiProvider.Host, ct);
        Assert.Equal("machine-jwt-token", creds.ApiKey);
        Assert.Equal("https://cloud.intochat.test/compute/v1", creds.Endpoint);
    }

    [Fact]
    public async Task ModelClientFactory_FailsOverViaTypedCloudFallbackResolver()
    {
        var ct = TestContext.Current.CancellationToken;
        var resolver = new VaultCredentialResolver(new ConfigurationBuilder().Build(), allowEnvironmentFallback: false);
        var discovery = new CliToolDiscovery(new FakeCliToolEnvironment(["gemini"]));
        var runner = new ScriptedCliProcessRunner("typed-cloud-fallback");
        var factory = new ModelClientFactory(
            resolver,
            runner,
            discovery,
            ensureLlamaCppEndpoint: (_, _) => throw new DeviceUnavailableException("GPU offline"));

        using var client = await factory.CreateAsync(KnownModels.Qwen25Coder14BUncensored, null, ct);
        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "ping")], cancellationToken: ct);
        Assert.Equal("typed-cloud-fallback", response.Text);
    }

    [Fact]
    public async Task ModelClientFactory_SupportsAllFourCliAgents()
    {
        var ct = TestContext.Current.CancellationToken;
        var resolver = new VaultCredentialResolver(new ConfigurationBuilder().Build(), allowEnvironmentFallback: false);
        var discovery = new CliToolDiscovery(new FakeCliToolEnvironment(["gemini", "agy", "claude", "codex"]));
        var runner = new ScriptedCliProcessRunner("ok-cli");
        var factory = new ModelClientFactory(resolver, runner, discovery);

        foreach (var card in new[] { KnownModels.GeminiCliPro, KnownModels.GeminiNeon, KnownModels.ClaudeCliSonnet, KnownModels.CodexCliGpt54 })
        {
            using var client = await factory.CreateAsync(card, null, ct);
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: ct);
            Assert.Equal("ok-cli", response.Text);
        }
    }

    [Fact]
    public void NativeSherpaVoiceEngine_RegisteredInDiAndValidatesPathsLazily()
    {
        var services = new ServiceCollection();
        AssistantSoftware.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var engine = provider.GetRequiredService<ISherpaVoiceEngine>();
        Assert.IsType<NativeSherpaVoiceEngine>(engine);

        var missingDir = Path.Combine(Path.GetTempPath(), $"missing-sherpa-{Guid.NewGuid():N}");
        Assert.Throws<DirectoryNotFoundException>(() => engine.CreateTts(missingDir));
        Assert.Throws<FileNotFoundException>(() => engine.CreateVad(Path.Combine(missingDir, "silero.onnx"), 16000));
    }

    [Fact]
    public async Task ToolExecutionGate_PersistsApprovalsViaIToolApprovalPolicyProxy()
    {
        var ct = TestContext.Current.CancellationToken;
        var policy = new InMemoryToolApprovalPolicy();
        var gate = new ToolExecutionGate(TimeProvider.System, fastCdcStore: null, proxies: new SinglePolicyProxies(policy));
        var req = new ToolExecutionRequest("local", "conv-wave5", "fs_write", Path: "/workspace/notes.md", WorkspaceRoot: "/workspace", IsWriteOperation: true);

        var first = await gate.EvaluateAsync(req, (_, _, _) => ValueTask.FromResult((true, (int)ToolApprovalScope.Always)), ct);
        Assert.True(first.Allowed);
        Assert.Equal(ToolApprovalScope.Always, first.GrantedScope);

        var second = await gate.EvaluateAsync(req, promptAsync: null, ct);
        Assert.True(second.Allowed);
        Assert.Equal(ToolApprovalScope.Always, second.GrantedScope);

        var guarded = await gate.EvaluateAsync(req with { ToolName = "os_shell_run", Command = "rm -rf /" }, promptAsync: null, ct);
        Assert.False(guarded.Allowed);
        Assert.True(guarded.HardGuardTriggered);
    }

    [Fact]
    public async Task VerifiedAssetDownloader_Enforces115PercentHeadroomAndSha256()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Throws<IOException>(() => VerifiedAssetDownloader.EnsureDiskHeadroom("m.gguf", 1000, 0, _ => 1149));
        VerifiedAssetDownloader.EnsureDiskHeadroom("m.gguf", 1000, 0, _ => 1150);

        var payload = Encoding.UTF8.GetBytes("wave5-verified-asset-payload");
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(payload));
        var tempFile = Path.Combine(Path.GetTempPath(), $"wave5-sha-{Guid.NewGuid():N}.bin");
        try
        {
            await File.WriteAllBytesAsync(tempFile, payload, ct);
            await VerifiedAssetDownloader.VerifySha256OrThrowAsync(tempFile, "m.bin", expectedSha, ct);
        }
        finally { if (File.Exists(tempFile)) { File.Delete(tempFile); } }
    }

    [Fact]
    public void MuseGlimmer15_FourTierVramFitAnd12SlotCapabilityBelt()
    {
        const long GiB = 1024L * 1024L * 1024L;
        var tier32 = HardwareReadinessTierEvaluator.EvaluateHardware(new Hardware(64 * GiB, 32 * GiB, [Accelerator.Cuda]));
        var tier24 = HardwareReadinessTierEvaluator.EvaluateHardware(new Hardware(64 * GiB, 24 * GiB, [Accelerator.Cuda]));
        var tier16 = HardwareReadinessTierEvaluator.EvaluateHardware(new Hardware(32 * GiB, 16 * GiB, [Accelerator.Cuda]));
        var tier4 = HardwareReadinessTierEvaluator.EvaluateHardware(new Hardware(8 * GiB, 4 * GiB, []));

        Assert.Equal("Local Heavy", tier32.ReadinessTier);
        Assert.Equal(KnownModels.MuseGlimmer15.Id.Value, tier32.RecommendedModelId);
        Assert.Equal("Hybrid", tier24.ReadinessTier);
        Assert.Equal(KnownModels.MuseGlimmer15.Id.Value, tier24.RecommendedModelId);
        Assert.Equal("Hybrid", tier16.ReadinessTier);
        Assert.Equal(KnownModels.Qwen25Coder14BUncensored.Id.Value, tier16.RecommendedModelId);
        Assert.Equal("Cloud Offload", tier4.ReadinessTier);

        var catalog = Enumerable.Range(1, 20)
            .Select(i => new BeltToolEntry($"tool_{i}", $"Capability {i} calendar sync", [$"tag{i}"], AIFunctionFactory.Create(() => i, $"tool_{i}")))
            .ToArray();
        var belt = new CapabilityBelt([], catalog, null, null, "hello");
        Assert.True(belt.ActiveTools.Count <= CapabilityBelt.MaxBeltSlots);
        var found = belt.SearchTools("calendar");
        Assert.Contains("tool_", found, StringComparison.Ordinal);
        Assert.True(belt.ActiveTools.Count <= CapabilityBelt.MaxBeltSlots);
    }

    private sealed class FakeDeviceLinkCredentialsProvider(string origin, string token) : IDeviceLinkCredentialsProvider
    {
        public Uri? TryGetServerUri() => new(origin);
        public ValueTask<bool> TryAuthorizeRequestAsync(HttpRequestMessage request, CancellationToken ct = default) => ValueTask.FromResult(true);
        public ValueTask<DeviceStreamCredentials?> TryCreateStreamCredentialsAsync(Uri httpStreamUri, bool forceRefresh = false, CancellationToken ct = default)
            => ValueTask.FromResult<DeviceStreamCredentials?>(new DeviceStreamCredentials(token, "proof", TimeProvider.System.GetUtcNow().AddHours(1)));
    }

    private sealed class FakeCliToolEnvironment(IEnumerable<string> bins) : ICliToolEnvironment
    {
        private readonly HashSet<string> _bins = new(bins, StringComparer.OrdinalIgnoreCase);
        public bool IsWindows => false;
        public string? GetEnvironmentVariable(string name) => name == "PATH" ? "/usr/local/bin" : null;
        public string GetUserProfileDirectory() => "/home/test";
        public bool FileExists(string path) => _bins.Contains(Path.GetFileName(path));
        public bool DirectoryExists(string path) => true;
    }

    private sealed class ScriptedCliProcessRunner(string response) : ICliProcessRunner
    {
        public async IAsyncEnumerable<string> StreamAsync(CliProcessRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield return response;
        }
    }

    private sealed class InMemoryToolApprovalPolicy : IToolApprovalPolicy
    {
        private readonly HashSet<string> _always = new(StringComparer.OrdinalIgnoreCase);
        private DateTimeOffset? _sessionExpires;
        public Task<ToolApprovalStatus> GetStatusAsync(string toolName)
            => Task.FromResult(new ToolApprovalStatus(_sessionExpires > TimeProvider.System.GetUtcNow(), _always.Contains(toolName), _sessionExpires));
        public Task GrantSessionTrustAsync(TimeSpan ttl) { _sessionExpires = TimeProvider.System.GetUtcNow().Add(ttl); return Task.CompletedTask; }
        public Task RevokeSessionTrustAsync() { _sessionExpires = null; return Task.CompletedTask; }
        public Task GrantAlwaysAllowAsync(string toolName) { _always.Add(toolName); return Task.CompletedTask; }
        public Task RevokeAlwaysAllowAsync(string toolName) { _always.Remove(toolName); return Task.CompletedTask; }
    }

    private sealed class SinglePolicyProxies(IToolApprovalPolicy policy) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => (T)(object)policy;
    }
}
