using DigitalBrain;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class VoiceSettings
{
    internal const string VoicePersonaVariable = "ai.voice.persona";
    internal const string DefaultOpenAiRealtimeVoice = "alloy";
    private const int MaxVoiceChars = 128;

    private static readonly HashSet<string> OpenAiRealtimeVoices = new(StringComparer.OrdinalIgnoreCase)
    {
        "alloy",
        "ash",
        "ballad",
        "coral",
        "echo",
        "sage",
        "shimmer",
        "verse",
        "marin",
        "cedar",
    };

    public static string ResolveOpenAiRealtimeVoice(string? raw, string fallback = DefaultOpenAiRealtimeVoice)
    {
        var safeFallback = TryNormalizeOpenAiRealtimeVoice(fallback) ?? DefaultOpenAiRealtimeVoice;
        return TryNormalizeOpenAiRealtimeVoice(raw) ?? safeFallback;
    }

    private static string? TryNormalizeOpenAiRealtimeVoice(string? raw)
    {
        var normalized = NormalizeVoicePersona(raw);
        if (normalized is null)
        {
            return null;
        }

        return OpenAiRealtimeVoices.Contains(normalized)
            ? normalized.ToLowerInvariant()
            : null;
    }

    public static async Task<string?> ReadVoicePersonaAsync(
        INeuronProxies? proxies,
        BrainId brain,
        CancellationToken ct)
    {
        if (proxies is null || string.IsNullOrWhiteSpace(brain.Value))
        {
            return null;
        }

        try
        {
            var settings = await proxies.Get<IUserSettings>(new NeuronId(brain, "os.settings", "settings")).Read().WaitAsync(ct).ConfigureAwait(false);
            var raw = (settings.Variables ?? [])
                .FirstOrDefault(static v => string.Equals(v.Key, VoicePersonaVariable, StringComparison.Ordinal))
                ?.Value;
            return NormalizeVoicePersona(raw);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<TalkEvent>.Instance.LogSwallowed(error, "reading ai.voice.persona from user settings");
            return null;
        }
    }

    internal static string? NormalizeVoicePersona(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
            || trimmed.Length > MaxVoiceChars
            || trimmed.Any(char.IsControl))
        {
            return null;
        }

        return trimmed;
    }
}
