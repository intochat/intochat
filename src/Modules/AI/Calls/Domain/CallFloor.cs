namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum AudioRoute
{
    /// <summary>Audio streams to the realtime assistant session, which hears and answers it.</summary>
    Assistant,

    /// <summary>Audio goes to per-speaker transcription only; the assistant answers only when addressed.</summary>
    Transcribe,
}

/// <summary>
/// Who holds the floor in a call: alone with the assistant, everyone talks to it; in a group it listens
/// only while someone holds Push-to-Ask. One instance per live call session.
/// </summary>
internal sealed class CallFloor
{
    private int _asking;
    private int _askTurnPending;

    public void Ask(bool active)
    {
        Volatile.Write(ref _asking, active ? 1 : 0);
        if (active) { Volatile.Write(ref _askTurnPending, 1); }
    }

    public bool IsAsking => Volatile.Read(ref _asking) == 1;

    public AudioRoute Route(int humans) => humans <= 1 || IsAsking ? AudioRoute.Assistant : AudioRoute.Transcribe;

    /// <summary>True once for the first utterance transcribed after a Push-to-Ask press.</summary>
    public bool TakeAskTurn() => Interlocked.Exchange(ref _askTurnPending, 0) == 1;
}
