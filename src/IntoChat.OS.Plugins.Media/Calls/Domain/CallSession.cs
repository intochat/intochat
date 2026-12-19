using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum CallAudience
{
    SoloOwner,
    Group,
}

internal enum AssistantPresence
{
    Answering,
    CaptionsOnly,
}

internal enum TurnAction
{
    Capture,
    AnswerFromAudio,
    AnswerFromText,
}

internal sealed class CallSession(BrainId hostBrain)
{
    private int _humans;
    private int _ownerPresent;

    public BrainId HostBrain { get; } = hostBrain;
    public BrainId OwnerBrain => HostBrain;
    public AssistantPresence Assistant { get; set; } = AssistantPresence.CaptionsOnly;
    public int Humans => Volatile.Read(ref _humans);
    public CallAudience Audience => Humans <= 1 ? CallAudience.SoloOwner : CallAudience.Group;
    public bool OwnerPresent => Volatile.Read(ref _ownerPresent) == 1;
    public bool IsSoloOwnerCall => Audience is CallAudience.SoloOwner && OwnerPresent;
    public bool Answers => Assistant is AssistantPresence.Answering && OwnerPresent;

    public void Seed(int humans, bool ownerPresent)
    {
        Volatile.Write(ref _humans, Math.Max(0, humans));
        Volatile.Write(ref _ownerPresent, ownerPresent ? 1 : 0);
    }

    public void Joined(string identity)
    {
        Interlocked.Increment(ref _humans);
        NoteOwner(identity, present: true);
    }

    public void Left(string identity)
    {
        while (true)
        {
            var current = Volatile.Read(ref _humans);
            if (current <= 0) { break; }
            if (Interlocked.CompareExchange(ref _humans, current - 1, current) == current) { break; }
        }

        NoteOwner(identity, present: false);
    }

    private void NoteOwner(string identity, bool present)
    {
        if (!string.Equals(identity, HostBrain.Value, StringComparison.Ordinal)) { return; }
        Volatile.Write(ref _ownerPresent, present ? 1 : 0);
    }
}
