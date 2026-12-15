using System.Collections.Frozen;
using System.Globalization;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

internal sealed record SherpaModelAssets(
    Uri KokoroArchiveUrl,
    long KokoroArchiveBytes,
    string KokoroArchiveSha256,
    Uri VadUrl,
    long VadBytes,
    string VadSha256,
    Uri? SupertonicArchiveUrl = null,
    long SupertonicArchiveBytes = 0,
    string? SupertonicArchiveSha256 = null)
{
    public long TotalBytes => KokoroArchiveBytes + VadBytes;

    public long SupertonicTotalBytes => SupertonicArchiveBytes + VadBytes;

    public static SherpaModelAssets Default { get; } = new(
        SherpaModels.KokoroArchiveUrl,
        SherpaModels.KokoroArchiveBytes,
        SherpaModels.KokoroArchiveSha256,
        SherpaModels.VadUrl,
        SherpaModels.VadBytes,
        SherpaModels.VadSha256,
        SherpaModels.SupertonicArchiveUrl,
        SherpaModels.SupertonicArchiveBytes,
        SherpaModels.SupertonicArchiveSha256);
}

internal static class SherpaModels
{
    public const string SdkVersion = "2.0.3";
    public const string KokoroDirectoryName = "kokoro-multi-lang-v1_0";
    public const string KokoroArchiveName = "kokoro-multi-lang-v1_0.tar.bz2";
    public const string KokoroModelFileName = "model.onnx";
    public const string VadFileName = "silero_vad_v5.onnx";

    public const string SupertonicDirectoryName = "sherpa-onnx-supertonic-3-tts-int8-2026-05-11";
    public const string SupertonicArchiveName = "sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2";
    public const string SupertonicVocoderFileName = "vocoder.int8.onnx";

    public static readonly Uri KokoroArchiveUrl =
        new("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-multi-lang-v1_0.tar.bz2");

    public const long KokoroArchiveBytes = 349_886_476L;
    public const string KokoroArchiveSha256 = "60703707bc05ccd48d60e1eb723f38b07d6e474795a0b6a588d7220400e0f7a4";

    public static readonly Uri SupertonicArchiveUrl =
        new("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/sherpa-onnx-supertonic-3-tts-int8-2026-05-11.tar.bz2");

    public const long SupertonicArchiveBytes = 128_774_318L;
    public const string SupertonicArchiveSha256 = "82fa96f91c4ef8abaae3a14a3f4153facf88bed821d1f7331cec2700f432c427";

    public static readonly Uri VadUrl =
        new("https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/silero_vad_v5.onnx");

    public const long VadBytes = 2_313_101L;
    public const string VadSha256 = "6b99cbfd39246b6706f98ec13c7c50c6b299181f2474fa05cbc8046acc274396";

    public const long TotalDownloadBytes = KokoroArchiveBytes + VadBytes;
    public const long SupertonicTotalDownloadBytes = SupertonicArchiveBytes + VadBytes;

    public const int KokoroSampleRate = 24_000;
    public const int SupertonicSampleRate = 44_100;
    public const int DefaultSpeakerId = 3; // af_heart (warm, natural US English female; far better prosody than af_alloy)
    public const string DefaultVoiceName = "af_heart";
    public const int DefaultSupertonicSpeakerId = 5; // F1 in Supertonic 3 10-speaker bank (M1..M5 = 0..4, F1..F5 = 5..9)

    // Embedded in kokoro-multi-lang-v1_0/model.onnx (id2speaker metadata, 54 voices: 0..53).
    public static readonly FrozenDictionary<string, int> Speakers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["af_alloy"] = 0,
        ["af_aoede"] = 1,
        ["af_bella"] = 2,
        ["af_heart"] = 3,
        ["af_jessica"] = 4,
        ["af_kore"] = 5,
        ["af_nicole"] = 6,
        ["af_nova"] = 7,
        ["af_river"] = 8,
        ["af_sarah"] = 9,
        ["af_sky"] = 10,
        ["am_adam"] = 11,
        ["am_echo"] = 12,
        ["am_eric"] = 13,
        ["am_fenrir"] = 14,
        ["am_liam"] = 15,
        ["am_michael"] = 16,
        ["am_onyx"] = 17,
        ["am_puck"] = 18,
        ["am_santa"] = 19,
        ["bf_alice"] = 20,
        ["bf_emma"] = 21,
        ["bf_isabella"] = 22,
        ["bf_lily"] = 23,
        ["bm_daniel"] = 24,
        ["bm_fable"] = 25,
        ["bm_george"] = 26,
        ["bm_lewis"] = 27,
        ["ef_dora"] = 28,
        ["em_alex"] = 29,
        ["ff_siwis"] = 30,
        ["hf_alpha"] = 31,
        ["hf_beta"] = 32,
        ["hm_omega"] = 33,
        ["hm_psi"] = 34,
        ["if_sara"] = 35,
        ["im_nicola"] = 36,
        ["jf_alpha"] = 37,
        ["jf_gongitsune"] = 38,
        ["jf_nezumi"] = 39,
        ["jf_tebukuro"] = 40,
        ["jm_kumo"] = 41,
        ["pf_dora"] = 42,
        ["pm_alex"] = 43,
        ["pm_santa"] = 44,
        ["zf_xiaobei"] = 45,
        ["zf_xiaoni"] = 46,
        ["zf_xiaoxiao"] = 47,
        ["zf_xiaoyi"] = 48,
        ["zm_yunjian"] = 49,
        ["zm_yunxi"] = 50,
        ["zm_yunxia"] = 51,
        ["zm_yunyang"] = 52,
        ["em_santa"] = 53,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Maps cross-provider OpenAI / Gemini persona names (exposed in SettingsApp) onto natural Kokoro voices.
    public static readonly FrozenDictionary<string, int> PersonaAliases = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["heart"] = 3,      // af_heart
        ["bella"] = 2,      // af_bella
        ["nicole"] = 6,     // af_nicole
        ["nova"] = 7,       // af_nova
        ["sarah"] = 9,      // af_sarah
        ["sky"] = 10,       // af_sky
        ["marin"] = 3,      // af_heart
        ["coral"] = 2,      // af_bella
        ["shimmer"] = 6,    // af_nicole
        ["alloy"] = 0,      // af_alloy
        ["aoede"] = 1,      // af_aoede
        ["kore"] = 5,       // af_kore
        ["sage"] = 21,      // bf_emma (British female)
        ["emma"] = 21,      // bf_emma
        ["lily"] = 23,      // bf_lily
        ["echo"] = 12,      // am_echo
        ["fenrir"] = 14,    // am_fenrir
        ["michael"] = 16,   // am_michael
        ["onyx"] = 17,      // am_onyx
        ["puck"] = 18,      // am_puck
        ["cedar"] = 16,     // am_michael
        ["ash"] = 15,       // am_liam
        ["verse"] = 24,     // bm_daniel (British male)
        ["ballad"] = 26,    // bm_george (British male)
        ["fable"] = 25,     // bm_fable
        ["charon"] = 26,    // bm_george
        ["daniel"] = 24,    // bm_daniel
        ["george"] = 26,    // bm_george
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Supertonic 3 10-speaker voice bank (M1..M5 = 0..4, F1..F5 = 5..9) + cross-provider persona aliases.
    public static readonly FrozenDictionary<string, int> SupertonicSpeakers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["m1"] = 0,
        ["m2"] = 1,
        ["m3"] = 2,
        ["m4"] = 3,
        ["m5"] = 4,
        ["f1"] = 5,
        ["f2"] = 6,
        ["f3"] = 7,
        ["f4"] = 8,
        ["f5"] = 9,
        // Female personas -> F1..F5
        ["af_heart"] = 5,
        ["heart"] = 5,
        ["marin"] = 5,
        ["af_bella"] = 6,
        ["bella"] = 6,
        ["coral"] = 6,
        ["bf_emma"] = 7,
        ["emma"] = 7,
        ["sage"] = 7,
        ["af_nova"] = 8,
        ["nova"] = 8,
        ["kore"] = 8,
        ["af_kore"] = 8,
        ["aoede"] = 9,
        ["af_aoede"] = 9,
        ["alloy"] = 5,
        ["af_alloy"] = 5,
        // Male personas -> M1..M5
        ["am_fenrir"] = 0,
        ["fenrir"] = 0,
        ["am_michael"] = 1,
        ["michael"] = 1,
        ["cedar"] = 1,
        ["bm_george"] = 2,
        ["george"] = 2,
        ["charon"] = 2,
        ["onyx"] = 2,
        ["am_onyx"] = 2,
        ["bm_daniel"] = 3,
        ["daniel"] = 3,
        ["verse"] = 3,
        ["puck"] = 4,
        ["am_puck"] = 4,
        ["echo"] = 4,
        ["am_echo"] = 4,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static int ResolveSpeakerId(string? voiceId)
    {
        if (string.IsNullOrWhiteSpace(voiceId))
        {
            return DefaultSpeakerId;
        }

        var trimmed = voiceId.Trim();
        if (Speakers.TryGetValue(trimmed, out var id))
        {
            return id;
        }

        if (PersonaAliases.TryGetValue(trimmed, out var aliasId))
        {
            return aliasId;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric)
            && numeric >= 0
            && numeric < Speakers.Count)
        {
            return numeric;
        }

        return DefaultSpeakerId;
    }

    public static int ResolveSupertonicSpeakerId(string? voiceId)
    {
        if (string.IsNullOrWhiteSpace(voiceId))
        {
            return DefaultSupertonicSpeakerId;
        }

        var trimmed = voiceId.Trim();
        if (SupertonicSpeakers.TryGetValue(trimmed, out var id))
        {
            return id;
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric)
            && numeric >= 0
            && numeric < 10)
        {
            return numeric;
        }

        return DefaultSupertonicSpeakerId;
    }

    /// <summary>
    /// Detects the Supertonic 3 language tag ("uk", "ru", or "en"/"na") from text script.
    /// Ukrainian-specific Cyrillic letters (і, ї, є, ґ) and apostrophe patterns select "uk";
    /// Russian-specific Cyrillic letters (ы, э, ё, ъ) or general Cyrillic select "ru".
    /// </summary>
    public static string DetectLanguage(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "en";
        }

        var cyrillicCount = 0;
        var latinCount = 0;
        var hasUkrainianSpecific = false;
        var hasRussianSpecific = false;

        foreach (var ch in text)
        {
            var lower = char.ToLowerInvariant(ch);
            if (lower is 'і' or 'ї' or 'є' or 'ґ')
            {
                cyrillicCount++;
                hasUkrainianSpecific = true;
            }
            else if (lower is 'ы' or 'э' or 'ё' or 'ъ')
            {
                cyrillicCount++;
                hasRussianSpecific = true;
            }
            else if (lower is >= 'а' and <= 'я')
            {
                cyrillicCount++;
            }
            else if (lower is >= 'a' and <= 'z')
            {
                latinCount++;
            }
        }

        if (cyrillicCount > 0 && cyrillicCount >= latinCount / 3)
        {
            if (hasUkrainianSpecific && !hasRussianSpecific)
            {
                return "uk";
            }

            if (hasRussianSpecific && !hasUkrainianSpecific)
            {
                return "ru";
            }

            return hasUkrainianSpecific ? "uk" : "ru";
        }

        return "en";
    }

    public static bool ContainsCyrillic(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch is (>= '\u0400' and <= '\u04FF') or (>= '\u0500' and <= '\u052F'))
            {
                return true;
            }
        }

        return false;
    }
}
