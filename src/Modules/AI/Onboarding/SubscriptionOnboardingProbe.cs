using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.OS.Modules.AI.Onboarding;

public sealed record DetectedSubscriptionDto(
    string ProviderId,
    string DisplayName,
    bool Detected,
    string? Detail);

public sealed record HardwareFitSummaryDto(
    long RamBytes,
    long VramBytes,
    string[] Accelerators,
    string ReadinessTier,
    string RecommendedModelId,
    string RecommendedFit,
    string Summary);

public sealed record OnboardingProbeResponse(
    DetectedSubscriptionDto[] Subscriptions,
    bool HasLocalOllama,
    string[] ConfiguredCloudKeys,
    HardwareFitSummaryDto Hardware);

internal sealed class SubscriptionOnboardingProbe(
    IHardwareProbe? hardwareProbe = null,
    IAiCredentials? credentials = null,
    IEnumerable<ILocalRuntime>? localRuntimes = null,
    string? userHomeDirectory = null,
    Func<string, bool>? executableDetector = null,
    Func<CancellationToken, Task<bool>>? ollamaDetector = null)
{
    private static readonly AiProvider[] KeyedCloudProviders =
    [
        AiProvider.OpenRouter,
        AiProvider.OpenAI,
        AiProvider.Anthropic,
        AiProvider.Google,
        AiProvider.XAI,
    ];

    private readonly string _home = string.IsNullOrWhiteSpace(userHomeDirectory)
        ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        : userHomeDirectory;
    private readonly Func<string, bool> _hasExecutable = executableDetector ?? (static cmd => ExecutableLocator.TryResolve(cmd, out _));

    public async Task<OnboardingProbeResponse> ProbeAsync(CancellationToken ct = default)
    {
        var subscriptions = DetectSubscriptions();
        var hasOllama = await DetectLocalOllamaAsync(ct).ConfigureAwait(false);
        var cloudKeys = await DetectConfiguredCloudKeysAsync(ct).ConfigureAwait(false);
        var hardware = SummarizeHardware();
        return new OnboardingProbeResponse(subscriptions, hasOllama, cloudKeys, hardware);
    }

    private DetectedSubscriptionDto[] DetectSubscriptions() =>
    [
        ProbeCliAndConfig("claude-cli", "Claude Code CLI", ".claude", "claude"),
        ProbeCliAndConfig("codex-cli", "Codex CLI", ".codex", "codex"),
        ProbeAntigravity(),
    ];

    private DetectedSubscriptionDto ProbeCliAndConfig(string providerId, string displayName, string configFolder, string binaryName)
    {
        var configPath = string.IsNullOrWhiteSpace(_home) ? string.Empty : Path.Combine(_home, configFolder);
        var hasDir = !string.IsNullOrWhiteSpace(configPath) && Directory.Exists(configPath);
        var hasCli = _hasExecutable(binaryName);
        var detail = (hasDir, hasCli) switch
        {
            (true, true) => $"~/{configFolder} and {binaryName} CLI detected",
            (true, false) => $"~/{configFolder} detected",
            (false, true) => $"{binaryName} CLI detected",
            _ => null,
        };
        return new DetectedSubscriptionDto(providerId, displayName, hasDir || hasCli, detail);
    }

    private DetectedSubscriptionDto ProbeAntigravity()
    {
        var hasCli = _hasExecutable("agy");
        return new DetectedSubscriptionDto("antigravity", "Antigravity", hasCli, hasCli ? "agy CLI detected" : null);
    }

    private async Task<bool> DetectLocalOllamaAsync(CancellationToken ct)
    {
        if (ollamaDetector is not null) { return await ollamaDetector(ct).ConfigureAwait(false); }
        var ollama = localRuntimes?.FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        if (ollama is not null)
        {
            try { return (await ollama.Probe(ct).ConfigureAwait(false)).Reachable; }
            catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
        }

        return _hasExecutable("ollama");
    }

    private async Task<string[]> DetectConfiguredCloudKeysAsync(CancellationToken ct)
    {
        if (credentials is null) { return []; }
        var configured = new List<string>(KeyedCloudProviders.Length);
        foreach (var provider in KeyedCloudProviders)
        {
            if (await IsProviderCredentialReadyAsync(provider, ct).ConfigureAwait(false))
            {
                configured.Add(AiIntegrations.IdOf(provider));
            }
        }

        return [.. configured];
    }

    private async Task<bool> IsProviderCredentialReadyAsync(AiProvider provider, CancellationToken ct)
    {
        try
        {
            return await credentials!.IsReady(AiIntegrations.IdOf(provider), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private HardwareFitSummaryDto SummarizeHardware()
    {
        var hw = hardwareProbe?.Read() ?? new Hardware(0L, 0L, []);
        var tier = HardwareReadinessTierEvaluator.EvaluateHardware(hw);
        var accelerators = (hw.Accelerators ?? []).Select(static a => a.ToString()).ToArray();
        return new HardwareFitSummaryDto(
            hw.RamBytes,
            hw.VramBytes,
            accelerators,
            tier.ReadinessTier,
            tier.RecommendedModelId,
            tier.RecommendedFit.ToString(),
            tier.Summary);
    }
}
