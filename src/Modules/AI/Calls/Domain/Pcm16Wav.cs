using System.Buffers.Binary;

namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// PCM16 little-endian mono frames as a WAV container. Speech-to-text endpoints take a file, not
/// frames, and both the per-track transcriber and the readiness probe speak this format.
/// </summary>
internal static class Pcm16Wav
{
    public static MemoryStream Wrap(byte[] pcm16Le, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(pcm16Le);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);

        const short channels = 1;
        const short bitsPerSample = 16;
        const short blockAlign = channels * (bitsPerSample / 8);
        var byteRate = sampleRate * channels * (bitsPerSample / 8);
        var wav = new byte[44 + pcm16Le.Length];

        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcm16Le.Length);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcm16Le.Length);
        pcm16Le.CopyTo(wav.AsSpan(44));

        return new MemoryStream(wav, writable: false);
    }

    /// <summary>One second of silence: proves a credential, endpoint and deployment answer.</summary>
    public static MemoryStream SilentProbe(int sampleRate) => Wrap(new byte[sampleRate * 2], sampleRate);
}
