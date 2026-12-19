namespace IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;

public interface ISherpaVoiceEngine
{
    ISherpaTts CreateTts(string modelDirectory);

    ISherpaTts CreateSupertonicTts(string modelDirectory) => CreateTts(modelDirectory);

    ISherpaVad CreateVad(string modelPath, int sampleRate);
}

public interface ISherpaTts : IDisposable
{
    int SampleRate { get; }

    float[] Synthesize(string text, float speed, int speakerId, CancellationToken ct);

    float[] Synthesize(string text, float speed, int speakerId, string? language, CancellationToken ct)
        => Synthesize(text, speed, speakerId, ct);
}

public interface ISherpaVad : IDisposable
{
    int SampleRate { get; }

    int WindowSize { get; }

    void AcceptWaveform(float[] samples);

    bool IsSpeechDetected();

    bool IsEmpty();

    float[] PopSegment();

    void Flush();
}

internal sealed class UnavailableSherpaVoiceEngine : ISherpaVoiceEngine
{
    public static UnavailableSherpaVoiceEngine Instance { get; } = new();

    public ISherpaTts CreateTts(string modelDirectory)
        => throw new InvalidOperationException("SherpaOnnx voice engine is not registered in this host.");

    public ISherpaVad CreateVad(string modelPath, int sampleRate)
        => throw new InvalidOperationException("SherpaOnnx voice engine is not registered in this host.");
}
