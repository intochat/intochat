namespace IntoChat.OS.Modules.AI.Calls.Domain;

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

    public bool TakeAskTurn() => Interlocked.Exchange(ref _askTurnPending, 0) == 1;
}
