using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum CallAudience
{
    /// <summary>One human, the call's owner: the assistant hears the audio itself.</summary>
    SoloOwner,

    /// <summary>More than one human: the assistant has no audio and answers the transcript.</summary>
    Group,
}

internal enum AssistantPresence
{
    /// <summary>The realtime model is answering: it hears audio (solo) or transcript (group).</summary>
    Answering,

    /// <summary>No answering model. Captions still run; every turn is captured, none is answered.</summary>
    CaptionsOnly,
}

internal enum TurnAction
{
    /// <summary>Write the caption; the assistant must not speak.</summary>
    Capture,

    /// <summary>The model already receives this audio and answers on its own turn detection.</summary>
    AnswerFromAudio,

    /// <summary>The model has no audio of this turn: send the speaker-labelled text and ask it to answer.</summary>
    AnswerFromText,
}

/// <summary>
/// The live call's own state, written only by the LiveKit room events and once when the assistant
/// resolves. It replaces the <c>CountHumans(room)</c> predicates that used to decide captions,
/// answering and private tools from five places, so captions never depend on the assistant.
/// </summary>
internal sealed class CallSession(BrainId hostBrain)
{
    private int _humans;
    private int _ownerPresent;

    public BrainId HostBrain { get; } = hostBrain;

    /// <summary>The brain whose owner the assistant acts for. Never a guest in the room.</summary>
    public BrainId OwnerBrain => HostBrain;

    public AssistantPresence Assistant { get; set; } = AssistantPresence.CaptionsOnly;

    public int Humans => Volatile.Read(ref _humans);

    public CallAudience Audience => Humans <= 1 ? CallAudience.SoloOwner : CallAudience.Group;

    public bool OwnerPresent => Volatile.Read(ref _ownerPresent) == 1;

    /// <summary>Solo owner call: the only case that greets and reads private memory unprompted.</summary>
    public bool IsSoloOwnerCall => Audience is CallAudience.SoloOwner && OwnerPresent;

    /// <summary>Whether the model may answer at all. Captions do not consult this.</summary>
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
