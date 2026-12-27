using System.ComponentModel.DataAnnotations;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Screens;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Notes.Contracts;

public sealed class NotesOptions
{
    [Range(1, 3600)]
    public int AutoMemoryThresholdSeconds { get; set; } = 20;
}

[OptionsValidator]
internal sealed partial class NotesOptionsValidator : IValidateOptions<NotesOptions>;

[GenerateSerializer, Signal("notes.dictation.completed")]
public sealed record DictationCompleted(
    [property: Id(0)] string RecordingId,
    [property: Id(1)] string Text) : Signal;

[GenerateSerializer, Signal("notes.recorded")]
public sealed record NoteRecorded(
    [property: Id(0)] string RecordingId,
    [property: Id(1)] string Title,
    [property: Id(2)] StorageRef NoteRef) : Signal;

[GenerateSerializer, Immutable, Alias("notes.recording-outcome")]
public sealed record RecordingOutcome(
    [property: Id(0)] string RecordingId,
    [property: Id(1)] bool IndexedToMemory,
    [property: Id(2)] string Text,
    [property: Id(3)] string? Title = null,
    [property: Id(4)] StorageRef? NoteRef = null,
    [property: Id(5)] StorageRef? AudioRef = null)
{
    public static RecordingOutcome EphemeralDictation(string recordingId, string text)
        => new(recordingId, IndexedToMemory: false, Text: text);

    public static RecordingOutcome IndexedNote(string recordingId, string title, StorageRef noteRef, StorageRef audioRef)
        => new(recordingId, IndexedToMemory: true, Text: title, Title: title, NoteRef: noteRef, AudioRef: audioRef);
}

[GenerateSerializer, Immutable, Alias("notes.summary")]
public sealed record NoteSummary(
    [property: Id(0)] string NoteId,
    [property: Id(1)] string Title,
    [property: Id(2)] StorageRef NoteRef,
    [property: Id(3)] StorageRef? AudioRef,
    [property: Id(4)] TimeSpan Duration,
    [property: Id(5)] DateTimeOffset UpdatedAtUtc);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface INotesRecorder : INeuron
{
    const string TypeName = "notes.recorder";
    const string DefaultKey = "default";

    Task<string> StartRecordingAsync(string? titleHint = null, string contentType = "audio/wav", CancellationToken ct = default);
    Task AppendAudioAsync(string recordingId, byte[] chunk, CancellationToken ct = default);
    Task<RecordingOutcome> StopRecordingAsync(string recordingId, CancellationToken ct = default);
    Task<NoteSummary> UpsertNoteAsync(string noteId, string title, string markdown, CancellationToken ct = default);
    Task<NoteSummary[]> ListNotesAsync(CancellationToken ct = default);
}

[NeuronAlias("app.notes"), DefaultNeuronType("app.notes")]
public interface INotesScreen : IScreen;
