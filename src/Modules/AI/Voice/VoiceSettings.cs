using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Voice;

internal static partial class VoiceSettings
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
        CancellationToken ct,
        ILogger? logger = null)
    {
        if (proxies is null || string.IsNullOrWhiteSpace(brain.Value))
        {
            return null;
        }

        var log = logger ?? NullLogger.Instance;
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
            Warn_reading_ai_voice_persona_from_user_s(log, error);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading ai.voice.persona from user settings")]
    private static partial void Warn_reading_ai_voice_persona_from_user_s(ILogger logger, Exception exception);
}
