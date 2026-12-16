using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Computes <see cref="LocalModelReadinessSnapshot"/> across local inference runtimes
/// (<c>llama.cpp</c>, <c>Ollama</c>, <c>FoundryLocal</c>, <c>SherpaOnnx</c> + Silero VAD)
/// and host VRAM fit (<see cref="VramFitReport"/>).
/// </summary>
public sealed class LocalModelReadinessProbe
{
    private readonly LocalRuntimeInventory _inventory;
    private readonly IHardwareProbe? _hardware;
    private readonly IVoiceActivityDetector? _vad;
    private readonly IOptionsMonitor<DevicesOptions>? _devicesOptions;
    private readonly string? _sherpaModelDirectory;
    private readonly int _contextWindowTokens;

    [ActivatorUtilitiesConstructor]
    public LocalModelReadinessProbe(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _inventory = new LocalRuntimeInventory(
            services,
            logger: services.GetService<ILogger<LocalRuntimeInventory>>());
        _hardware = services.GetService<IHardwareProbe>();
        _vad = services.GetService<IVoiceActivityDetector>();
        _devicesOptions = services.GetService<IOptionsMonitor<DevicesOptions>>();
        _sherpaModelDirectory = _devicesOptions?.CurrentValue.SherpaOnnx.ModelDirectory;
        _contextWindowTokens = _devicesOptions?.CurrentValue.LlamaCpp.ContextWindowTokens ?? 16_384;
    }

    internal LocalModelReadinessProbe(
        IEnumerable<ILocalRuntime> runtimes,
        IHardwareProbe? hardware = null,
        IVoiceActivityDetector? vad = null,
        string? sherpaModelDirectory = null,
        int contextWindowTokens = 16_384,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        _inventory = new LocalRuntimeInventory(runtimes, logger: loggerFactory?.CreateLogger<LocalRuntimeInventory>());
        _hardware = hardware;
        _vad = vad;
        _sherpaModelDirectory = sherpaModelDirectory;
        _contextWindowTokens = contextWindowTokens;
    }

    public Task<LocalModelReadinessSnapshot> ProbeAsync(CancellationToken ct = default)
        => ProbeAsync(brain: null, ct);

    public Task<LocalModelReadinessSnapshot> ProbeAsync(BrainId? brain, CancellationToken ct = default)
        => _inventory.EvaluateReadinessAsync(
            hardware: _hardware?.Read(),
            vad: _vad,
            sherpaModelDirectory: _sherpaModelDirectory ?? _devicesOptions?.CurrentValue.SherpaOnnx.ModelDirectory,
            contextWindowTokens: _devicesOptions?.CurrentValue.LlamaCpp.ContextWindowTokens ?? _contextWindowTokens,
            brain: brain,
            ct: ct);

    internal static string FormatUnavailableMessage(LocalModelReadinessSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var parts = new List<string>();
        if (snapshot.MissingOrUnhealthy.Length > 0)
        {
            parts.Add($"Missing or unhealthy local models: {string.Join("; ", snapshot.MissingOrUnhealthy)}.");
        }

        var vramGiB = snapshot.VramFitReport.TotalVramBytes / (1024d * 1024d * 1024d);
        parts.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"VRAM={vramGiB:F1} GiB, recommended chat model='{snapshot.VramFitReport.RecommendedChatModelId}' (pureVRAM={snapshot.VramFitReport.FitsPureVram})."));
        parts.Add("Run 'dotnet run intochat.cs ensure-local-models' to verify or install local models.");
        return string.Join(' ', parts);
    }
}

/// <summary>
/// Governed CLI/AppHost runner for <c>dotnet run intochat.cs ensure-local-models</c>.
/// Verifies and bootstraps local models (<c>Qwen2.5-Coder-14B</c> / <c>Qwen3.5-4B</c>,
/// <c>embeddinggemma</c>, <c>kokoro-82m</c> + Silero VAD <c>silero_vad_v5.onnx</c>).
/// </summary>
public static class LocalModelReadinessBootstrap
{
    public const int UsageExitCode = 2;

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        var checkOnly = false;
        var json = false;
        var skipHear = false;
        string? home = null;
        string? modelOverride = null;
        int? contextTokensOverride = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--check" or "--dry-run":
                    checkOnly = true;
                    break;
                case "--json":
                    json = true;
                    break;
                case "--skip-hear":
                    skipHear = true;
                    break;
                case "--home" when i + 1 < args.Length:
                    home = args[++i];
                    break;
                case "--model" when i + 1 < args.Length:
                    modelOverride = args[++i];
                    break;
                case "--context-tokens" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCtx) || parsedCtx < 512)
                    {
                        await output.WriteLineAsync("--context-tokens must be an integer >= 512.".AsMemory(), ct).ConfigureAwait(false);
                        return UsageExitCode;
                    }
                    contextTokensOverride = parsedCtx;
                    break;
                default:
                    await output.WriteLineAsync($"Unknown option '{arg}'. Usage: ensure-local-models [--check] [--json] [--home <path>] [--model <id>] [--skip-hear] [--context-tokens <n>]".AsMemory(), ct).ConfigureAwait(false);
                    return UsageExitCode;
            }
        }

        var cfgMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
        };
        if (!string.IsNullOrWhiteSpace(home))
        {
            cfgMap[IntoChatOSNames.HomeKey] = home;
        }
        if (contextTokensOverride is { } ctxTokens)
        {
            cfgMap["Modules:devices:Options:LlamaCpp:ContextWindowTokens"] = ctxTokens.ToString(CultureInfo.InvariantCulture);
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(cfgMap)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddOsEgressHost(config);
        DevicesModule.ConfigureServices(services, config);
        services.AddSingleton<LocalModelReadinessProbe>(static sp => new LocalModelReadinessProbe(sp));

        await using var provider = services.BuildServiceProvider();
        var probe = provider.GetRequiredService<LocalModelReadinessProbe>();
        var runtimes = provider.GetServices<ILocalRuntime>().ToArray();
        var inventory = new LocalRuntimeInventory(provider, runtimes, NullLogger<LocalRuntimeInventory>.Instance);

        var initial = await probe.ProbeAsync(ct).ConfigureAwait(false);
        if (!checkOnly)
        {
            var runtimeSnapshot = await inventory.ProbeAsync(ct).ConfigureAwait(false);

            // 1. Chat LLM: Qwen2.5-Coder-14B-Uncensored (Pure-VRAM) or Qwen3.5-4B fallback.
            var targetChatId = !string.IsNullOrWhiteSpace(modelOverride)
                ? modelOverride.Trim()
                : initial.VramFitReport.RecommendedChatModelId;
            if (!initial.ChatReady || (!string.IsNullOrWhiteSpace(modelOverride) && !string.Equals(initial.ActiveChatModelId, targetChatId, StringComparison.OrdinalIgnoreCase)))
            {
                await TryInstallModelAsync(inventory, runtimeSnapshot, new ModelId(targetChatId), output, json, ct).ConfigureAwait(false);
            }

            // 2. Compass Embedder: embeddinggemma.
            if (!initial.CompassReady)
            {
                await TryInstallModelAsync(inventory, runtimeSnapshot, KnownModels.EmbeddingGemma.Id, output, json, ct).ConfigureAwait(false);
            }

            // 3. Speak TTS + Silero VAD: kokoro-82m + silero_vad_v5.onnx.
            if (!initial.SpeakReady || !initial.VadReady)
            {
                await TryInstallModelAsync(inventory, runtimeSnapshot, KnownModels.Kokoro82M.Id, output, json, ct).ConfigureAwait(false);
            }

            // 4. Hear STT (optional on hosts without FoundryLocal): whisper-large-v3-turbo / whisper-small.
            if (!skipHear && !initial.HearReady)
            {
                var hearId = initial.VramFitReport.FitsPureVram
                    ? KnownModels.WhisperLargeV3Turbo.Id
                    : KnownModels.WhisperSmall.Id;
                await TryInstallModelAsync(inventory, runtimeSnapshot, hearId, output, json, ct).ConfigureAwait(false);
            }
        }

        var finalSnapshot = checkOnly ? initial : await probe.ProbeAsync(ct).ConfigureAwait(false);
        if (json)
        {
            var payload = JsonSerializer.Serialize(finalSnapshot, AiContractsJson.Default.LocalModelReadinessSnapshot);
            await output.WriteLineAsync(payload.AsMemory(), ct).ConfigureAwait(false);
        }
        else
        {
            await WriteHumanSummaryAsync(output, finalSnapshot, ct).ConfigureAwait(false);
        }

        return finalSnapshot.ChatReady && finalSnapshot.CompassReady && finalSnapshot.SpeakReady && finalSnapshot.VadReady
            ? 0
            : 1;
    }

    private static async Task TryInstallModelAsync(
        LocalRuntimeInventory inventory,
        LocalRuntimeSnapshot snapshot,
        ModelId modelId,
        TextWriter output,
        bool quietJson,
        CancellationToken ct)
    {
        var card = KnownModels.Find(modelId.Value);
        if (card is null)
        {
            if (!quietJson)
            {
                await output.WriteLineAsync($"[skip] Unknown model '{modelId.Value}'.".AsMemory(), ct).ConfigureAwait(false);
            }
            return;
        }

        if (card.Provider is AiProvider.Ollama or AiProvider.FoundryLocal
            && !snapshot.IsProviderReachable(card.Provider, out _))
        {
            if (!quietJson)
            {
                await output.WriteLineAsync($"[warn] {card.Provider} runtime is not reachable; skipping '{modelId.Value}'.".AsMemory(), ct).ConfigureAwait(false);
            }
            return;
        }

        var runtime = await inventory.FindRuntimeForModelAsync(card.Provider, card.Id.Value, ct).ConfigureAwait(false);
        if (runtime is null)
        {
            if (!quietJson)
            {
                await output.WriteLineAsync($"[warn] No runtime registered for {card.Provider} ({card.Id.Value}).".AsMemory(), ct).ConfigureAwait(false);
            }
            return;
        }

        if (!quietJson)
        {
            await output.WriteLineAsync($"[ensure] Ensuring '{card.Id.Value}' via {runtime.Id.Value}...".AsMemory(), ct).ConfigureAwait(false);
        }

        await foreach (var progress in runtime.Install(card.Id, ct).ConfigureAwait(false))
        {
            if (!quietJson && progress.State is InstallState.Ready or InstallState.Failed)
            {
                var detail = progress.State == InstallState.Ready
                    ? "ready"
                    : $"failed ({progress.Error ?? "unknown error"})";
                await output.WriteLineAsync($"[{runtime.Id.Value}] {card.Id.Value}: {detail}".AsMemory(), ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task WriteHumanSummaryAsync(TextWriter output, LocalModelReadinessSnapshot snapshot, CancellationToken ct)
    {
        var fit = snapshot.VramFitReport;
        var totalGiB = fit.TotalVramBytes / (1024d * 1024d * 1024d);
        var availGiB = fit.AvailableVramBytes / (1024d * 1024d * 1024d);
        var reqGiB = fit.RequiredBytes / (1024d * 1024d * 1024d);

        await output.WriteLineAsync("=== Local Model Readiness Snapshot ===".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"  VRAM Fit : total={totalGiB:F2} GiB, avail={availGiB:F2} GiB, req={reqGiB:F2} GiB, pureVram={fit.FitsPureVram}, recommended={fit.RecommendedChatModelId}").AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Chat     : {(snapshot.ChatReady ? $"READY ({snapshot.ActiveChatModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Compass  : {(snapshot.CompassReady ? $"READY ({snapshot.ActiveCompassModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Hear     : {(snapshot.HearReady ? $"READY ({snapshot.ActiveHearModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Speak    : {(snapshot.SpeakReady ? $"READY ({snapshot.ActiveSpeakModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  VAD      : {(snapshot.VadReady ? $"READY ({SherpaModels.VadFileName})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        if (snapshot.MissingOrUnhealthy.Length > 0)
        {
            await output.WriteLineAsync(("  Missing  : " + string.Join("; ", snapshot.MissingOrUnhealthy)).AsMemory(), ct).ConfigureAwait(false);
        }
    }
}
