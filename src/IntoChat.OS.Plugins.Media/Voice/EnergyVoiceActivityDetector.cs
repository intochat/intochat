using System.Buffers;
using System.Buffers.Binary;
using System.Numerics.Tensors;
using IntoChat.OS.Modules.Devices.Voice;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class EnergyVoiceActivityDetector(
    double speechThresholdRms = EnergyVoiceActivityDetector.DefaultSpeechThresholdRms,
    TimeSpan? minSpeechDuration = null,
    TimeSpan? silenceTailDuration = null,
    TimeSpan? maxUtteranceDuration = null,
    TimeSpan? preRollDuration = null) : IVoiceActivityDetector
{
    internal const double DefaultSpeechThresholdRms = 0.022;
    internal static readonly TimeSpan DefaultMinSpeechDuration = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan DefaultSilenceTailDuration = TimeSpan.FromMilliseconds(520);
    internal static readonly TimeSpan DefaultMaxUtteranceDuration = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan DefaultPreRollDuration = TimeSpan.FromMilliseconds(200);

    private readonly double _speechThresholdRms = speechThresholdRms > 0 ? speechThresholdRms : DefaultSpeechThresholdRms;
    private readonly TimeSpan _minSpeechDuration = minSpeechDuration ?? DefaultMinSpeechDuration;
    private readonly TimeSpan _silenceTailDuration = silenceTailDuration ?? DefaultSilenceTailDuration;
    private readonly TimeSpan _maxUtteranceDuration = maxUtteranceDuration ?? DefaultMaxUtteranceDuration;
    private readonly TimeSpan _preRollDuration = preRollDuration ?? DefaultPreRollDuration;

    public bool Ready => true;

    public IVoiceActivity Open(int sampleRate = 16_000)
    {
        if (sampleRate <= 0) { throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be positive."); }
        return new EnergyVadSession(sampleRate, _speechThresholdRms, _minSpeechDuration, _silenceTailDuration, _maxUtteranceDuration, _preRollDuration);
    }

    internal static double ComputeRms(ReadOnlySpan<byte> pcm16)
    {
        var sampleCount = pcm16.Length / 2;
        if (sampleCount == 0) { return 0; }

        var rented = ArrayPool<float>.Shared.Rent(sampleCount);
        try
        {
            var samples = rented.AsSpan(0, sampleCount);
            for (var i = 0; i < sampleCount; i++)
            {
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm16.Slice(i * 2, 2)) / 32768f;
            }

            return Math.Sqrt(TensorPrimitives.SumOfSquares(samples) / sampleCount);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }
    }
}
