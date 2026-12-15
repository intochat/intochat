namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// Who holds the floor: in a group the assistant answers only when someone holds Push-to-Ask.
/// One instance per live call session. It never decides where audio goes: a group call's audio
/// is always transcribed per participant and never forwarded to the model.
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

    /// <summary>True once for the first utterance transcribed after a Push-to-Ask press.</summary>
    public bool TakeAskTurn() => Interlocked.Exchange(ref _askTurnPending, 0) == 1;
}
