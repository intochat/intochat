using DigitalBrain;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Models;

internal static class LocalRuntimeReadinessEvaluator
{
    private static readonly string[] CompassPreference = [KnownModels.EmbeddingGemma.Id.Value];
    private static readonly string[] HearPreference = [KnownModels.WhisperLargeV3Turbo.Id.Value, KnownModels.WhisperSmall.Id.Value, KnownModels.WhisperTiny.Id.Value];
    private static readonly string[] SpeakPreference = [KnownModels.Kokoro82M.Id.Value, KnownModels.Supertonic3.Id.Value];

    internal static async Task<LocalModelReadinessSnapshot> EvaluateAsync(
        LocalRuntimeInventory inventory,
        IServiceProvider? services,
        Hardware? hardware,
        IVoiceActivityDetector? vad,
        string? sherpaModelDirectory,
        int contextWindowTokens,
        BrainId? brain,
        CancellationToken ct)
    {
        var snapshot = await inventory.ProbeAsync(brain, ct).ConfigureAwait(false);
        var resolvedHardware = hardware ?? services?.GetService<IHardwareProbe>()?.Read() ?? new Hardware(0, 0, []);
        var resolvedContextTokens = services?.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.LlamaCpp.ContextWindowTokens ?? contextWindowTokens;
        var vramFit = LlamaCppRuntime.ComputeVramFitReport(resolvedHardware, resolvedContextTokens);

        var installed = snapshot.InstalledById.Values.Select(static entry => entry.Card).DistinctBy(static card => card.Id.Value, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] chatPref = [KnownModels.Qwen3Abliterated14B.Id.Value, vramFit.RecommendedChatModelId, KnownModels.Qwen25Coder14BUncensored.Id.Value, KnownModels.Qwen25Coder14B.Id.Value, KnownModels.Qwen35.Id.Value, KnownModels.Gemma412B.Id.Value];

        var activeChat = PickPreferredModel(installed, Abilities.Text, chatPref);
        var activeCompass = PickPreferredModel(installed, Abilities.Embed, CompassPreference);
        var activeHear = PickPreferredModel(installed, Abilities.Hear, HearPreference);
        var activeSpeak = PickPreferredModel(installed, Abilities.Speak, SpeakPreference);

        var resolvedVad = vad ?? services?.GetService<IVoiceActivityDetector>();
        var resolvedSherpaDir = sherpaModelDirectory ?? services?.GetService<IOptionsMonitor<DevicesOptions>>()?.CurrentValue.SherpaOnnx.ModelDirectory;
        KokoroSpeechClient.IsVoicePipelineReady(resolvedSherpaDir, out var dirSpeakReady, out var dirVadReady);

        var speakReady = !string.IsNullOrEmpty(activeSpeak) || dirSpeakReady;
        var vadReady = resolvedVad?.Ready == true || dirVadReady;
        if (speakReady && string.IsNullOrEmpty(activeSpeak)) { activeSpeak = KnownModels.Kokoro82M.Id.Value; }

        var missing = BuildMissingList(vramFit.RecommendedChatModelId, !string.IsNullOrEmpty(activeChat), !string.IsNullOrEmpty(activeCompass), !string.IsNullOrEmpty(activeHear), speakReady, vadReady);
        return new LocalModelReadinessSnapshot(!string.IsNullOrEmpty(activeChat), !string.IsNullOrEmpty(activeCompass), !string.IsNullOrEmpty(activeHear), speakReady, vadReady,
            activeChat, activeCompass, activeHear, activeSpeak, vramFit, [.. missing]);
    }

    private static List<string> BuildMissingList(string recommendedChatId, bool chatReady, bool compassReady, bool hearReady, bool speakReady, bool vadReady)
    {
        var missing = new List<string>(5);
        if (!chatReady) { missing.Add($"chat: missing local LLM (recommended: {recommendedChatId})"); }
        if (!compassReady) { missing.Add($"compass: missing local embedding model ({KnownModels.EmbeddingGemma.Id.Value})"); }
        if (!hearReady) { missing.Add($"hear: missing local speech-to-text model ({KnownModels.WhisperLargeV3Turbo.Id.Value} / {KnownModels.WhisperSmall.Id.Value})"); }
        if (!speakReady) { missing.Add($"speak: missing local text-to-speech model ({KnownModels.Kokoro82M.Id.Value})"); }
        if (!vadReady) { missing.Add($"vad: missing Silero VAD ({SherpaModels.VadFileName})"); }
        return missing;
    }

    private static string PickPreferredModel(ModelCard[] installedCards, Abilities requiredAbility, string[] preferredIds)
    {
        var candidates = installedCards.Where(card => (card.Can & requiredAbility) == requiredAbility).ToArray();
        if (candidates.Length == 0) { return string.Empty; }

        foreach (var preferred in preferredIds)
        {
            if (string.IsNullOrWhiteSpace(preferred)) { continue; }
            var match = candidates.FirstOrDefault(c => string.Equals(c.Id.Value, preferred, StringComparison.OrdinalIgnoreCase));
            if (match is not null) { return match.Id.Value; }
        }

        return candidates[0].Id.Value;
    }
}
