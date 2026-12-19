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

internal static partial class SherpaModels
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
    public const int DefaultSpeakerId = 3;
    public const string DefaultVoiceName = "af_heart";
    public const int DefaultSupertonicSpeakerId = 5;

    public static int ResolveSpeakerId(string? voiceId)
    {
        if (string.IsNullOrWhiteSpace(voiceId)) { return DefaultSpeakerId; }

        var trimmed = voiceId.Trim();
        if (Speakers.TryGetValue(trimmed, out var id)) { return id; }
        if (PersonaAliases.TryGetValue(trimmed, out var aliasId)) { return aliasId; }
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric) && numeric >= 0 && numeric < Speakers.Count)
        {
            return numeric;
        }

        return DefaultSpeakerId;
    }

    public static int ResolveSupertonicSpeakerId(string? voiceId)
    {
        if (string.IsNullOrWhiteSpace(voiceId)) { return DefaultSupertonicSpeakerId; }

        var trimmed = voiceId.Trim();
        if (SupertonicSpeakers.TryGetValue(trimmed, out var id)) { return id; }
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric) && numeric >= 0 && numeric < 10)
        {
            return numeric;
        }

        return DefaultSupertonicSpeakerId;
    }

    public static string DetectLanguage(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return "en"; }

        var cyrillicCount = 0;
        var latinCount = 0;
        var hasUkrainianSpecific = false;
        var hasRussianSpecific = false;

        foreach (var ch in text)
        {
            var lower = char.ToLowerInvariant(ch);
            if (lower is 'і' or 'ї' or 'є' or 'ґ') { cyrillicCount++; hasUkrainianSpecific = true; }
            else if (lower is 'ы' or 'э' or 'ё' or 'ъ') { cyrillicCount++; hasRussianSpecific = true; }
            else if (lower is >= 'а' and <= 'я') { cyrillicCount++; }
            else if (lower is >= 'a' and <= 'z') { latinCount++; }
        }

        if (cyrillicCount > 0 && cyrillicCount >= latinCount / 3)
        {
            if (hasUkrainianSpecific && !hasRussianSpecific) { return "uk"; }
            if (hasRussianSpecific && !hasUkrainianSpecific) { return "ru"; }
            return hasUkrainianSpecific ? "uk" : "ru";
        }

        return "en";
    }

    public static bool ContainsCyrillic(string text)
    {
        if (string.IsNullOrEmpty(text)) { return false; }

        foreach (var ch in text)
        {
            if (ch is (>= '\u0400' and <= '\u04FF') or (>= '\u0500' and <= '\u052F')) { return true; }
        }

        return false;
    }
}
