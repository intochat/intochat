using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;

namespace Apple.Software.Mlx.Internal;

/// <summary>
/// Streaming 48 kHz studio TTS synthesizer (<c>Caramel-2</c>, Apache-2.0) backed by the
/// zero-Python <c>intochat-mlx-voice</c> (<c>mlx-c</c>) native sidecar over loopback IPC.
/// </summary>
internal sealed class Caramel2MlxTtsSynthesizer(IMlxSidecarTransport transport) : ITextToSpeechClient
{
    public const int SampleRateHz = 48_000;

    public TextToSpeechClientMetadata Metadata { get; } =
        new("Apple.Mlx.Caramel2", null, "caramel-2");

    public async Task<TextToSpeechResponse> GetAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        using var pcm = new MemoryStream();
        await foreach (var chunk in transport.StreamCaramel2Pcm48KhzAsync(
            text,
            options?.VoiceId,
            options?.Speed ?? 1.0f,
            cancellationToken).ConfigureAwait(false))
        {
            pcm.Write(chunk);
        }

        var wav = WrapWav(pcm.ToArray(), SampleRateHz);
        return new TextToSpeechResponse([new DataContent(wav, "audio/wav")])
        {
            ModelId = options?.ModelId ?? "caramel-2",
        };
    }

    public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(
        string text,
        TextToSpeechOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        await foreach (var chunk in transport.StreamCaramel2Pcm48KhzAsync(
            text,
            options?.VoiceId,
            options?.Speed ?? 1.0f,
            cancellationToken).ConfigureAwait(false))
        {
            var wavChunk = WrapWav(chunk, SampleRateHz);
            yield return new TextToSpeechResponseUpdate([new DataContent(wavChunk, "audio/wav")])
            {
                ModelId = options?.ModelId ?? "caramel-2",
                Kind = TextToSpeechResponseUpdateKind.AudioUpdated,
            };
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType == typeof(TextToSpeechClientMetadata) ? Metadata : null;
    }

    public void Dispose()
    {
    }

    internal static byte[] WrapWav(byte[] pcm16, int sampleRateHz)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        var byteRate = sampleRateHz * channels * (bitsPerSample / 8);
        const short blockAlign = channels * (bitsPerSample / 8);

        var wav = new byte[44 + pcm16.Length];
        Encoding.ASCII.GetBytes("RIFF", wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16.Length);
        Encoding.ASCII.GetBytes("WAVE", wav.AsSpan(8, 4));
        Encoding.ASCII.GetBytes("fmt ", wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRateHz);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        Encoding.ASCII.GetBytes("data", wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16.Length);
        Buffer.BlockCopy(pcm16, 0, wav, 44, pcm16.Length);
        return wav;
    }
}
