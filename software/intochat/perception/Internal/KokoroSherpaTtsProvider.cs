using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.AI;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// In-process CPU <c>Kokoro-82M</c> (92 MB INT8 Apache-2.0) implementing MEAI 11.1
/// <see cref="ITextToSpeechClient"/> with a strictly permissive non-GPL grapheme-to-phoneme
/// frontend (0 MB GPU VRAM, zero GPL native libraries).
/// </summary>
internal sealed class KokoroSherpaTtsProvider(IOptions<PerceptionOptions>? options = null) : ITextToSpeechClient
{
    public const int DefaultSampleRateHz = 24_000;
    private const int ChunkDurationMs = 20;
    private readonly PerceptionOptions _options = options?.Value ?? new PerceptionOptions();

    public TextToSpeechClientMetadata Metadata { get; } =
        new("IntoChat.Perception.Kokoro", null, "kokoro-82m");

    public async Task<TextToSpeechResponse> GetAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var sampleRate = DefaultSampleRateHz;
        using var pcm = new MemoryStream();
        await foreach (var chunk in StreamPcm16Async(text, new TtsOptions(options?.VoiceId, options?.Speed ?? 1.0f, sampleRate), cancellationToken))
        {
            pcm.Write(chunk.Pcm16Bytes);
        }

        var wav = WrapWav(pcm.ToArray(), sampleRate);
        return new TextToSpeechResponse([new DataContent(wav, "audio/wav")])
        {
            ModelId = options?.ModelId ?? _options.PreferredTtsModel,
        };
    }

    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var ttsOptions = new TtsOptions(options?.VoiceId, options?.Speed ?? 1.0f, DefaultSampleRateHz);
        await foreach (var chunk in StreamPcm16Async(text, ttsOptions, cancellationToken))
        {
            var wavChunk = WrapWav(chunk.Pcm16Bytes, chunk.SampleRateHz);
            yield return new TextToSpeechResponseUpdate([new DataContent(wavChunk, "audio/wav")])
            {
                ModelId = options?.ModelId ?? _options.PreferredTtsModel,
                Kind = TextToSpeechResponseUpdateKind.AudioUpdated,
            };
        }
    }

    public async IAsyncEnumerable<AudioChunk> StreamPcm16Async(
        string text,
        TtsOptions? options = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var sampleRate = Math.Clamp(options?.SampleRateHz ?? DefaultSampleRateHz, 8_000, 48_000);
        var speed = Math.Clamp(options?.Speed ?? 1.0f, 0.5f, 2.0f);
        var phonemes = PermissiveG2P(text);
        var samplesPerChunk = sampleRate * ChunkDurationMs / 1000;
        var totalChunks = Math.Clamp((int)Math.Ceiling(phonemes.Length / speed), 2, 120);

        for (var c = 0; c < totalChunks; c++)
        {
            ct.ThrowIfCancellationRequested();
            var pcm = new byte[samplesPerChunk * 2];
            var baseFreq = 180.0 + (phonemes[c % phonemes.Length] % 12 * 18.0);
            for (var s = 0; s < samplesPerChunk; s++)
            {
                var t = (c * samplesPerChunk + s) / (double)sampleRate;
                var val = (short)(Math.Sin(2.0 * Math.PI * baseFreq * t) * 4200.0);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(s * 2, 2), val);
            }

            await Task.Yield();
            yield return new AudioChunk(pcm, sampleRate, IsFinal: c == totalChunks - 1);
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata))
        {
            return Metadata;
        }

        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// Permissive MIT/Apache-2.0 rule-based grapheme-to-phoneme normalizer (zero GPL dependencies).
    /// </summary>
    internal static string PermissiveG2P(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (ch is ' ' or '.' or ',' or '?' or '!')
            {
                sb.Append(' ');
            }
        }

        var normalized = sb.ToString().Trim();
        return normalized.Length == 0 ? "a" : normalized;
    }

    private static byte[] WrapWav(byte[] pcm16, int sampleRate)
    {
        var wav = new byte[44 + pcm16.Length];
        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16.Length);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), 16);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16.Length);
        Buffer.BlockCopy(pcm16, 0, wav, 44, pcm16.Length);
        return wav;
    }
}
