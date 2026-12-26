using IntoChat.UI;
using Orleans.Runtime;

namespace IntoChat.Notes.Internal;

[GenerateSerializer, Alias("notes.screen-state")]
internal sealed class NotesScreenState
{
    [Id(0)]
    public string? ActiveNoteId { get; set; }

    [Id(1)]
    public bool IsRecording { get; set; }
}

[GrainType("screen.notes")]
internal sealed class NotesScreen(
    [PersistentState("notes-screen", "brain-state")] IPersistentState<NotesScreenState> state)
    : Screen<NotesScreenState>(state)
{
    protected override View Render(NotesScreenState state)
        => new("Notes", new EmptyStateNode("Notes", state.IsRecording ? "Recording..." : state.ActiveNoteId ?? "Ready"));
}
