using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Onboarding;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Tests.Support.Fakes.Devices;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class SubscriptionOnboardingProbeFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const long GiB = 1024L * 1024L * 1024L;
    private readonly string _tempHome = Path.Combine(Path.GetTempPath(), "intochat-onboard-" + Guid.NewGuid().ToString("N")[..8]);

    public SubscriptionOnboardingProbeFacts() => Directory.CreateDirectory(_tempHome);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempHome)) { Directory.Delete(_tempHome, recursive: true); } }
        catch (IOException ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    [Fact]
    public async Task DetectsClaudeCodexAntigravityOllamaCloudKeysAndHardwareSummary()
    {
        Directory.CreateDirectory(Path.Combine(_tempHome, ".claude"));
        Directory.CreateDirectory(Path.Combine(_tempHome, ".codex"));
        var creds = new StubAiCredentials(["openrouter", "anthropic"]);
        var ollama = new FakeLocalRuntime(RuntimeId.Ollama);
        var probe = new SubscriptionOnboardingProbe(
            new StubHardwareProbe(new Hardware(64L * GiB, 24L * GiB, [Accelerator.Cpu, Accelerator.Cuda])),
            creds,
            [ollama],
            _tempHome,
            executableDetector: static cmd => cmd is "claude" or "agy");

        var response = await probe.ProbeAsync(Ct);

        Assert.Equal(3, response.Subscriptions.Length);
        Assert.DoesNotContain(response.Subscriptions, static s => s.ProviderId.Contains("opencode", StringComparison.OrdinalIgnoreCase));
        Assert.True(Assert.Single(response.Subscriptions, static s => s.ProviderId == "claude-cli").Detected);
        Assert.True(Assert.Single(response.Subscriptions, static s => s.ProviderId == "codex-cli").Detected);
        Assert.True(Assert.Single(response.Subscriptions, static s => s.ProviderId == "antigravity").Detected);
        Assert.True(response.HasLocalOllama);
        Assert.Contains("openrouter", response.ConfiguredCloudKeys);
        Assert.Contains("anthropic", response.ConfiguredCloudKeys);
        Assert.DoesNotContain("openai", response.ConfiguredCloudKeys);
        Assert.Equal("Hybrid", response.Hardware.ReadinessTier);
        Assert.Equal(KnownModels.MuseGlimmer15.Id.Value, response.Hardware.RecommendedModelId);
        Assert.Equal(nameof(Fit.Good), response.Hardware.RecommendedFit);
    }

    [Fact]
    public async Task ReportsAbsentSubscriptionsWhenDirectoriesAndBinariesDoNotExist()
    {
        var probe = new SubscriptionOnboardingProbe(
            new StubHardwareProbe(new Hardware(8L * GiB, 4L * GiB, [Accelerator.Cpu])),
            new StubAiCredentials([]),
            [],
            _tempHome,
            executableDetector: static _ => false,
            ollamaDetector: static _ => Task.FromResult(false));

        var response = await probe.ProbeAsync(Ct);

        Assert.All(response.Subscriptions, static s => Assert.False(s.Detected));
        Assert.False(response.HasLocalOllama);
        Assert.Empty(response.ConfiguredCloudKeys);
        Assert.Equal("Cloud Offload", response.Hardware.ReadinessTier);
    }

    [Fact]
    public void SettingsProviderProjectionFormatsClaudeCliAndCodexCliRows()
    {
        var cards = new[]
        {
            new ModelCard(new("claude-sonnet-4-6"), AiProvider.ClaudeCli, "Claude", "Claude Sonnet", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Deep),
        };
        var availability = new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude-sonnet-4-6"] = new(new("claude-sonnet-4-6"), Ready: true, Reason: null),
        };

        var rows = SettingsProviderProjection.BuildProviderRows(cards, availability, deviceView: null, "http://localhost:11434");

        var claudeRow = Assert.Single(rows, static r => r.Provider == AiProvider.ClaudeCli);
        var codexRow = Assert.Single(rows, static r => r.Provider == AiProvider.CodexCli);
        Assert.Equal("Claude Code CLI", claudeRow.Label);
        Assert.Contains("Ready", claudeRow.Status, StringComparison.Ordinal);
        Assert.Equal("Codex CLI", codexRow.Label);
        Assert.Contains("Not detected", codexRow.Status, StringComparison.Ordinal);
    }

    private sealed class StubAiCredentials(IReadOnlyCollection<string> readyIds) : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot
            {
                IntegrationId = integrationId,
                Status = readyIds.Contains(integrationId) ? IntegrationStatus.Ready : IntegrationStatus.Unconfigured,
            });

        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class StubHardwareProbe(Hardware hardware) : IHardwareProbe
    {
        public Hardware Read() => hardware;
        public void ReportNpu() { }
    }
}
