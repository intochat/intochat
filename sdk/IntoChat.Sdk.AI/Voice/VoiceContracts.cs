namespace IntoChat.Sdk.AI.Voice;

[Flags]
public enum TranscriptionFormats
{
    None = 0,
    Text = 1,
    Json = 1 << 1,
    VerboseJson = 1 << 2,
    Srt = 1 << 3,
    Vtt = 1 << 4,
}

public sealed record VoiceClientReadiness(bool IsLoaded, string? ModelId = null);

public interface IOwnerVoicePreemptionHook
{
    IDisposable BeginSession(string sessionId);
    void RenewSession(string sessionId);
}
