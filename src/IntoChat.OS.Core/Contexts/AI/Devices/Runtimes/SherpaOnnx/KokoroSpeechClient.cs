using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

// Lightweight non-owning handle returned per Speak() call; SherpaOnnxRuntime owns the underlying
// ISherpaTts engine so disposing a wrapped OpenTelemetryTextToSpeechClient after one request
// never destroys the shared native TTS instance.
internal sealed class KokoroSpeechClient : ITextToSpeechClient
{
    private static readonly FrozenSet<string> CommonAbbreviations = new[]
    {
        "mr", "mrs", "ms", "dr", "prof", "sr", "jr", "st", "vs", "etc", "inc", "ltd", "co", "corp",
        "no", "vol", "fig", "approx", "est", "dept", "univ", "jan", "feb", "mar", "apr", "jun",
        "jul", "aug", "sep", "sept", "oct", "nov", "dec", "м", "вул", "просп", "р", "ст", "ім", "т", "г",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly Func<ISherpaTts> _resolveTts;
    private readonly Func<ISherpaTts?>? _tryResolveMultilingualTts;
    private readonly bool _isSupertonicPrimary;
    private readonly string _modelId;
    private readonly TextToSpeechClientMetadata _metadata;

    public KokoroSpeechClient(
        Func<ISherpaTts> resolveTts,
        Func<ISherpaTts?>? tryResolveMultilingualTts = null,
        bool isSupertonicPrimary = false,
        string? modelId = null)
    {
        ArgumentNullException.ThrowIfNull(resolveTts);
        _resolveTts = resolveTts;
        _tryResolveMultilingualTts = tryResolveMultilingualTts;
        _isSupertonicPrimary = isSupertonicPrimary;
        _modelId = string.IsNullOrWhiteSpace(modelId) ? KnownModels.Kokoro82M.Id.Value : modelId;
        _metadata = new TextToSpeechClientMetadata("sherpa-onnx", defaultModelId: _modelId);
    }

    public async Task<TextToSpeechResponse> GetAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        cancellationToken.ThrowIfCancellationRequested();

        var speed = ResolveSpeed(options?.Speed);
        var (tts, speakerId, lang, defaultRate) = SelectEngine(text, options?.VoiceId);
        var samples = await Task.Run(() => tts.Synthesize(text, speed, speakerId, lang, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        var pcm = FloatToPcm16(samples);
        var sampleRate = tts.SampleRate > 0 ? tts.SampleRate : defaultRate;

        return new TextToSpeechResponse([new DataContent(pcm, $"audio/pcm;rate={sampleRate}")])
        {
            ModelId = _modelId,
        };
    }

    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        cancellationToken.ThrowIfCancellationRequested();

        var speed = ResolveSpeed(options?.Speed);

        foreach (var sentence in SplitSentences(text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (tts, speakerId, lang, defaultRate) = SelectEngine(sentence, options?.VoiceId);
            var sampleRate = tts.SampleRate > 0 ? tts.SampleRate : defaultRate;
            var samples = await Task.Run(() => tts.Synthesize(sentence, speed, speakerId, lang, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            var pcm = FloatToPcm16(samples);
            yield return new TextToSpeechResponseUpdate([new DataContent(pcm, $"audio/pcm;rate={sampleRate}")])
            {
                Kind = TextToSpeechResponseUpdateKind.AudioUpdated,
                ModelId = _modelId,
            };
        }
    }

    private (ISherpaTts Engine, int SpeakerId, string? Language, int DefaultSampleRate) SelectEngine(string text, string? voiceId)
    {
        if (_isSupertonicPrimary)
        {
            return (
                _resolveTts(),
                SherpaModels.ResolveSupertonicSpeakerId(voiceId),
                SherpaModels.DetectLanguage(text),
                SherpaModels.SupertonicSampleRate);
        }

        // Kokoro does not phonemize Cyrillic (Ukrainian / Russian). When Supertonic 3 is installed,
        // automatically route Cyrillic text to Supertonic 3 with matching gender/persona style.
        if (SherpaModels.ContainsCyrillic(text) && _tryResolveMultilingualTts?.Invoke() is { } supertonic)
        {
            return (
                supertonic,
                SherpaModels.ResolveSupertonicSpeakerId(voiceId),
                SherpaModels.DetectLanguage(text),
                SherpaModels.SupertonicSampleRate);
        }

        return (
            _resolveTts(),
            SherpaModels.ResolveSpeakerId(voiceId),
            null,
            SherpaModels.KokoroSampleRate);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null)
        {
            return null;
        }

        if (serviceType == typeof(TextToSpeechClientMetadata))
        {
            return _metadata;
        }

        return serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose() { }

    internal static bool IsVoicePipelineReady(string? modelDirectory, out bool speakReady, out bool vadReady)
    {
        if (string.IsNullOrWhiteSpace(modelDirectory) || !Directory.Exists(modelDirectory))
        {
            speakReady = false;
            vadReady = false;
            return false;
        }

        vadReady = File.Exists(Path.Combine(modelDirectory, SherpaModels.VadFileName));
        var kokoroReady = File.Exists(Path.Combine(modelDirectory, SherpaModels.KokoroDirectoryName, SherpaModels.KokoroModelFileName));
        var supertonicReady = File.Exists(Path.Combine(modelDirectory, SherpaModels.SupertonicDirectoryName, SherpaModels.SupertonicVocoderFileName));
        speakReady = kokoroReady || supertonicReady;
        return vadReady && speakReady;
    }

    private static float ResolveSpeed(float? speed)
        => speed is > 0f ? Math.Clamp(speed.Value, 0.5f, 2.0f) : 1.0f;

    internal static byte[] FloatToPcm16(ReadOnlySpan<float> samples)
    {
        var pcm = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var clamped = Math.Clamp(samples[i], -1f, 1f);
            var value = (short)Math.Round(clamped * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), value);
        }

        return pcm;
    }

    internal static IReadOnlyList<string> SplitSentences(string text)
    {
        var result = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '.' or '!' or '?' or '\n')
            {
                if (ch == '.' && ShouldKeepDotInSentence(text, i))
                {
                    continue;
                }

                var end = i + 1;
                while (end < text.Length && text[end] is '.' or '!' or '?' or '"' or '\'' or ')' or ']')
                {
                    end++;
                }

                var piece = text[start..end].Trim();
                if (piece.Length > 0)
                {
                    result.Add(piece);
                }

                start = end;
                i = end - 1;
            }
        }

        if (start < text.Length)
        {
            var tail = text[start..].Trim();
            if (tail.Length > 0)
            {
                result.Add(tail);
            }
        }

        return result;
    }

    private static bool ShouldKeepDotInSentence(string text, int dotIndex)
    {
        // Decimal numbers, versions, or file extensions (e.g. "3.14", "v1.1", "model.onnx").
        if (dotIndex > 0
            && dotIndex + 1 < text.Length
            && char.IsLetterOrDigit(text[dotIndex - 1])
            && char.IsLetterOrDigit(text[dotIndex + 1]))
        {
            return true;
        }

        // Ellipsis ("...") keeps dots grouped until the trailing dot.
        if (dotIndex + 1 < text.Length && text[dotIndex + 1] == '.')
        {
            return true;
        }

        // Common titles & abbreviations ("Dr. Smith", "vs. them", "e.g.", "вул. Хрещатик").
        var wordEnd = dotIndex;
        var wordStart = wordEnd;
        while (wordStart > 0 && char.IsLetter(text[wordStart - 1]))
        {
            wordStart--;
        }

        var wordLen = wordEnd - wordStart;
        if (wordLen == 1 && char.IsUpper(text[wordStart]))
        {
            return true;
        }

        if (wordLen > 0 && CommonAbbreviations.Contains(text[wordStart..wordEnd]))
        {
            return true;
        }

        return false;
    }
}
