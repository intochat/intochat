using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// Domain Value Object mapping the owner's configured language (<see cref="UserSettingsState.Language"/>)
/// to strict ISO-639-1 Speech-to-Text language hints and deterministic Speech-to-Speech system directives
/// so Whisper and Realtime models never hallucinate Spanish or Finnish on background clicks or breaths.
/// </summary>
internal readonly record struct VoiceLocalePolicy(string DisplayLanguage, string IsoCode)
{
    public static readonly VoiceLocalePolicy DefaultEnglish = new("English", "en");

    public static VoiceLocalePolicy FromUserSetting(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultEnglish;
        }

        var trimmed = raw.Trim();
        var normalized = trimmed.ToLowerInvariant();
        if (normalized.Contains('-'))
        {
            normalized = normalized.Split('-', 2)[0];
        }
        else if (normalized.Contains('_'))
        {
            normalized = normalized.Split('_', 2)[0];
        }

        return normalized switch
        {
            "en" or "english" => DefaultEnglish,
            "uk" or "ukrainian" or "українська" => new("Ukrainian", "uk"),
            "de" or "german" or "deutsch" => new("German", "de"),
            "es" or "spanish" or "español" or "espanol" => new("Spanish", "es"),
            "fr" or "french" or "français" or "francais" => new("French", "fr"),
            "pl" or "polish" or "polski" => new("Polish", "pl"),
            "fi" or "finnish" or "suomi" => new("Finnish", "fi"),
            "it" or "italian" or "italiano" => new("Italian", "it"),
            "pt" or "portuguese" or "português" or "portugues" => new("Portuguese", "pt"),
            "nl" or "dutch" or "nederlands" => new("Dutch", "nl"),
            "sv" or "swedish" or "svenska" => new("Swedish", "sv"),
            "no" or "nb" or "nn" or "norwegian" or "norsk" => new("Norwegian", "no"),
            "da" or "danish" or "dansk" => new("Danish", "da"),
            "cs" or "czech" or "čeština" or "cestina" => new("Czech", "cs"),
            "ja" or "japanese" or "日本語" => new("Japanese", "ja"),
            "ko" or "korean" or "한국어" => new("Korean", "ko"),
            "zh" or "chinese" or "中文" => new("Chinese", "zh"),
            _ when normalized.Length == 2 && char.IsLetter(normalized[0]) && char.IsLetter(normalized[1])
                => new(trimmed, normalized),
            _ => DefaultEnglish,
        };
    }

    public static async Task<VoiceLocalePolicy> ResolveForBrainAsync(
        INeuronProxies neurons,
        BrainId hostBrain,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        if (hostBrain.IsSystem || string.IsNullOrWhiteSpace(hostBrain.Value))
        {
            return DefaultEnglish;
        }

        try
        {
            var settings = await neurons
                .Get<IUserSettings>(new NeuronId(hostBrain, "os.settings", IUserSettings.DefaultKey))
                .Read()
                .WaitAsync(ct)
                .ConfigureAwait(false);
            return FromUserSetting(settings.Language);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Could not read IUserSettings language for brain {BrainId}; defaulting to English.", hostBrain.Value);
            return DefaultEnglish;
        }
    }

    public string BuildSystemDirective()
        => $"LANGUAGE RULE: Your default spoken and understood language is {DisplayLanguage} ('{IsoCode}'). "
            + $"Always start and reply in {DisplayLanguage}. Never switch to Spanish, Finnish, or any other language "
            + "due to ambient noise, mic clicks, breaths, or short ambiguous sounds—only switch languages if the user clearly speaks a complete sentence in another language.";

    public string BuildInitialGreetingPrompt()
        => $"[Call connected. Greet the user briefly in {DisplayLanguage} in one short, natural sentence.]";
}
