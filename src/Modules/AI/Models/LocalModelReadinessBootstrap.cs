using System.Globalization;
using System.Text.Json;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Models;

public static class LocalModelReadinessBootstrap
{
    public const int UsageExitCode = 2;

    private sealed record BootstrapArgs(bool CheckOnly, bool Json, bool SkipHear, string? Home, string? ModelOverride, int? ContextTokensOverride);

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        var parsed = await ParseArgsAsync(args, output, ct).ConfigureAwait(false);
        if (parsed is null) { return UsageExitCode; }

        await using var provider = BuildServiceProvider(parsed);
        var probe = provider.GetRequiredService<LocalModelReadinessProbe>();
        var inventory = new LocalRuntimeInventory(provider, provider.GetServices<ILocalRuntime>().ToArray(), NullLogger<LocalRuntimeInventory>.Instance);
        var initial = await probe.ProbeAsync(ct).ConfigureAwait(false);

        if (!parsed.CheckOnly)
        {
            await EnsureRequiredModelsAsync(inventory, initial, parsed, output, ct).ConfigureAwait(false);
        }

        var finalSnapshot = parsed.CheckOnly ? initial : await probe.ProbeAsync(ct).ConfigureAwait(false);
        await WriteOutputAsync(output, finalSnapshot, parsed.Json, ct).ConfigureAwait(false);
        return finalSnapshot.ChatReady && finalSnapshot.CompassReady && finalSnapshot.SpeakReady && finalSnapshot.VadReady ? 0 : 1;
    }

    private static async Task<BootstrapArgs?> ParseArgsAsync(string[] args, TextWriter output, CancellationToken ct)
    {
        var (checkOnly, json, skipHear) = (false, false, false);
        string? home = null, modelOverride = null;
        int? contextTokensOverride = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--check" or "--dry-run": checkOnly = true; break;
                case "--json": json = true; break;
                case "--skip-hear": skipHear = true; break;
                case "--home" when i + 1 < args.Length: home = args[++i]; break;
                case "--model" when i + 1 < args.Length: modelOverride = args[++i]; break;
                case "--context-tokens" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCtx) || parsedCtx < 512)
                    { await output.WriteLineAsync("--context-tokens must be an integer >= 512.".AsMemory(), ct).ConfigureAwait(false); return null; }
                    contextTokensOverride = parsedCtx;
                    break;
                default:
                    await output.WriteLineAsync($"Unknown option '{arg}'. Usage: ensure-local-models [--check] [--json] [--home <path>] [--model <id>] [--skip-hear] [--context-tokens <n>]".AsMemory(), ct).ConfigureAwait(false);
                    return null;
            }
        }

        return new BootstrapArgs(checkOnly, json, skipHear, home, modelOverride, contextTokensOverride);
    }

    private static ServiceProvider BuildServiceProvider(BootstrapArgs parsed)
    {
        var cfgMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal };
        if (!string.IsNullOrWhiteSpace(parsed.Home)) { cfgMap[IntoChatOSNames.HomeKey] = parsed.Home; }
        if (parsed.ContextTokensOverride is { } ctxTokens) { cfgMap["Modules:devices:Options:LlamaCpp:ContextWindowTokens"] = ctxTokens.ToString(CultureInfo.InvariantCulture); }

        var config = new ConfigurationBuilder().AddInMemoryCollection(cfgMap).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddOsEgressHost(config);
        DevicesHosting.ConfigureServices(services, config);
        services.AddSingleton<LocalModelReadinessProbe>(static sp => new LocalModelReadinessProbe(sp));
        return services.BuildServiceProvider();
    }

    private static async Task EnsureRequiredModelsAsync(
        LocalRuntimeInventory inventory, LocalModelReadinessSnapshot initial, BootstrapArgs parsed, TextWriter output, CancellationToken ct)
    {
        var runtimeSnapshot = await inventory.ProbeAsync(ct).ConfigureAwait(false);
        var targetChatId = !string.IsNullOrWhiteSpace(parsed.ModelOverride) ? parsed.ModelOverride.Trim() : initial.VramFitReport.RecommendedChatModelId;

        if (!initial.ChatReady || (!string.IsNullOrWhiteSpace(parsed.ModelOverride) && !string.Equals(initial.ActiveChatModelId, targetChatId, StringComparison.OrdinalIgnoreCase)))
        {
            await TryInstallModelAsync(inventory, runtimeSnapshot, new ModelId(targetChatId), output, parsed.Json, ct).ConfigureAwait(false);
        }
        if (!initial.CompassReady) { await TryInstallModelAsync(inventory, runtimeSnapshot, KnownModels.EmbeddingGemma.Id, output, parsed.Json, ct).ConfigureAwait(false); }
        if (!initial.SpeakReady || !initial.VadReady) { await TryInstallModelAsync(inventory, runtimeSnapshot, KnownModels.Kokoro82M.Id, output, parsed.Json, ct).ConfigureAwait(false); }
        if (!parsed.SkipHear && !initial.HearReady)
        {
            var hearId = initial.VramFitReport.FitsPureVram ? KnownModels.WhisperLargeV3Turbo.Id : KnownModels.WhisperSmall.Id;
            await TryInstallModelAsync(inventory, runtimeSnapshot, hearId, output, parsed.Json, ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteOutputAsync(TextWriter output, LocalModelReadinessSnapshot snapshot, bool json, CancellationToken ct)
    {
        if (json)
        {
            await output.WriteLineAsync(JsonSerializer.Serialize(snapshot, AiContractsJson.Default.LocalModelReadinessSnapshot).AsMemory(), ct).ConfigureAwait(false);
            return;
        }

        await WriteHumanSummaryAsync(output, snapshot, ct).ConfigureAwait(false);
    }

    private static async Task TryInstallModelAsync(
        LocalRuntimeInventory inventory, LocalRuntimeSnapshot snapshot, ModelId modelId, TextWriter output, bool quietJson, CancellationToken ct)
    {
        var card = KnownModels.Find(modelId.Value);
        if (card is null)
        {
            if (!quietJson) { await output.WriteLineAsync($"[skip] Unknown model '{modelId.Value}'.".AsMemory(), ct).ConfigureAwait(false); }
            return;
        }
        if (card.Provider is AiProvider.Ollama or AiProvider.FoundryLocal && !snapshot.IsProviderReachable(card.Provider, out _))
        {
            if (!quietJson) { await output.WriteLineAsync($"[warn] {card.Provider} runtime is not reachable; skipping '{modelId.Value}'.".AsMemory(), ct).ConfigureAwait(false); }
            return;
        }
        var runtime = await inventory.FindRuntimeForModelAsync(card.Provider, card.Id.Value, ct).ConfigureAwait(false);
        if (runtime is null)
        {
            if (!quietJson) { await output.WriteLineAsync($"[warn] No runtime registered for {card.Provider} ({card.Id.Value}).".AsMemory(), ct).ConfigureAwait(false); }
            return;
        }
        if (!quietJson) { await output.WriteLineAsync($"[ensure] Ensuring '{card.Id.Value}' via {runtime.Id.Value}...".AsMemory(), ct).ConfigureAwait(false); }

        await foreach (var progress in runtime.Install(card.Id, ct).ConfigureAwait(false))
        {
            if (!quietJson && progress.State is InstallState.Ready or InstallState.Failed)
            {
                var detail = progress.State == InstallState.Ready ? "ready" : $"failed ({progress.Error ?? "unknown error"})";
                await output.WriteLineAsync($"[{runtime.Id.Value}] {card.Id.Value}: {detail}".AsMemory(), ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task WriteHumanSummaryAsync(TextWriter output, LocalModelReadinessSnapshot snapshot, CancellationToken ct)
    {
        var fit = snapshot.VramFitReport;
        var (totalGiB, availGiB, reqGiB) = (fit.TotalVramBytes / 1073741824d, fit.AvailableVramBytes / 1073741824d, fit.RequiredBytes / 1073741824d);

        await output.WriteLineAsync("=== Local Model Readiness Snapshot ===".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"  VRAM Fit : total={totalGiB:F2} GiB, avail={availGiB:F2} GiB, req={reqGiB:F2} GiB, pureVram={fit.FitsPureVram}, recommended={fit.RecommendedChatModelId}").AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Chat     : {(snapshot.ChatReady ? $"READY ({snapshot.ActiveChatModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Compass  : {(snapshot.CompassReady ? $"READY ({snapshot.ActiveCompassModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Hear     : {(snapshot.HearReady ? $"READY ({snapshot.ActiveHearModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  Speak    : {(snapshot.SpeakReady ? $"READY ({snapshot.ActiveSpeakModelId})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        await output.WriteLineAsync($"  VAD      : {(snapshot.VadReady ? $"READY ({SherpaModels.VadFileName})" : "MISSING")}".AsMemory(), ct).ConfigureAwait(false);
        if (snapshot.MissingOrUnhealthy.Length > 0)
        {
            await output.WriteLineAsync($"  Missing  : {string.Join("; ", snapshot.MissingOrUnhealthy)}".AsMemory(), ct).ConfigureAwait(false);
        }
    }
}
