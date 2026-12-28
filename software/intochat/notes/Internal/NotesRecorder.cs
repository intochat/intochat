using IntoChat.Sdk.Orleans;
using IntoChat.Software.Notes.Contracts;
using ModelRole = IntoChat.Sdk.AI.ModelRole;
using System.Text;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Telemetry;
using Microsoft.Extensions.Options;
using Orleans.Runtime;

namespace IntoChat.Software.Notes.Internal;

[GenerateSerializer, Alias("notes.active-clip")]
internal sealed class ActiveRecordingClip
{
    [Id(0)]
    public string RecordingId { get; set; } = string.Empty;

    [Id(1)]
    public string? TitleHint { get; set; }

    [Id(2)]
    public string ContentType { get; set; } = "audio/wav";

    [Id(3)]
    public DateTimeOffset StartedAtUtc { get; set; }

    [Id(4)]
    public List<byte[]> Chunks { get; set; } = [];
}

[GenerateSerializer, Alias("notes.recorder-state")]
internal sealed class NotesRecorderState
{
    [Id(0)]
    public Dictionary<string, ActiveRecordingClip> ActiveClips { get; set; } = new(StringComparer.Ordinal);

    [Id(1)]
    public Dictionary<string, NoteSummary> Notes { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(INotesRecorder.TypeName)]
internal sealed class NotesRecorder(
    [PersistentState("notes-recorder", "brain-state")] IPersistentState<NotesRecorderState> state,
    IStorageMounts mounts,
    IOptions<NotesOptions> options,
    TimeProvider? timeProvider = null,
    IAiAudio? aiAudio = null,
    IAiAsk? aiAsk = null) : Neuron<NotesRecorderState>(state), INotesRecorder
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public async Task<string> StartRecordingAsync(
        string? titleHint = null,
        string contentType = "audio/wav",
        CancellationToken ct = default)
    {
        var recordingId = $"rec-{Guid.NewGuid():N}";
        State.ActiveClips[recordingId] = new ActiveRecordingClip
        {
            RecordingId = recordingId,
            TitleHint = titleHint,
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "audio/wav" : contentType,
            StartedAtUtc = _clock.GetUtcNow(),
        };
        await Save(State, []);
        return recordingId;
    }

    public async Task AppendAudioAsync(string recordingId, byte[] chunk, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordingId);
        ArgumentNullException.ThrowIfNull(chunk);

        if (!State.ActiveClips.TryGetValue(recordingId, out var clip))
        {
            throw new KeyNotFoundException($"Recording '{recordingId}' was not found.");
        }

        clip.Chunks.Add(chunk);
        await Save(State, []);
    }

    public async Task<RecordingOutcome> StopRecordingAsync(string recordingId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordingId);

        if (!State.ActiveClips.Remove(recordingId, out var clip))
        {
            throw new KeyNotFoundException($"Recording '{recordingId}' was not found.");
        }

        var stoppedAt = _clock.GetUtcNow();
        var duration = stoppedAt - clip.StartedAtUtc;
        var audioBytes = CombineChunks(clip.Chunks);

        var audio = aiAudio ?? Get<IAiAudio>(this.PeerId<IAiAudio>("default"));
        var transcript = await audio.TranscribeAsync(audioBytes, clip.ContentType, ct: ct);

        if (duration < TimeSpan.FromSeconds(options.Value.AutoMemoryThresholdSeconds))
        {
            await Save(State, [new DictationCompleted(recordingId, transcript.Text)]);
            return RecordingOutcome.EphemeralDictation(recordingId, transcript.Text);
        }

        var ask = aiAsk ?? Get<IAiAsk>(this.PeerId<IAiAsk>($"note-{recordingId}"));
        var structured = await ask.AskAsync(
            "Extract concise title, bullet notes, decisions, and action items.",
            transcript.Text,
            ModelRole.Fast,
            ct: ct);

        var title = ExtractTitle(structured.Text, clip.TitleHint, recordingId);
        var (audioRef, noteRef) = await PersistRecordingAsync(recordingId, audioBytes, clip.ContentType, structured.Text, ct);

        State.Notes[recordingId] = new NoteSummary(recordingId, title, noteRef, audioRef, duration, stoppedAt);
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "voice-memory"));
        await Save(State, [
            new NoteRecorded(recordingId, title, noteRef),
            new EpisodeCaptured(
                Scope: MemoryScope.Brain,
                SourceSoftware: "intochat/notes",
                SourceRef: recordingId,
                Title: title,
                VerbatimExcerpt: transcript.Text,
                GroundingRefs: [audioRef, noteRef],
                OccurredAt: stoppedAt),
        ]);

        return RecordingOutcome.IndexedNote(recordingId, title, noteRef, audioRef);
    }

    public async Task<NoteSummary> UpsertNoteAsync(string noteId, string title, string markdown, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(noteId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(markdown);

        var (mountLabel, storage) = await ResolvePrimaryStorageAsync(ct);
        var mdBytes = Encoding.UTF8.GetBytes(markdown);
        await storage.Write(WritePlan.WriteFile(new ItemId("notes"), $"{noteId}.md", mdBytes, ConflictPolicy.Overwrite), ct);

        var noteRef = new StorageRef(StorageUri.For(mountLabel, $"notes/{noteId}.md"), MediaType: "text/markdown");
        var summary = new NoteSummary(noteId, title, noteRef, AudioRef: null, TimeSpan.Zero, _clock.GetUtcNow());
        State.Notes[noteId] = summary;
        IntoChatTelemetry.NotesSaved.Add(1, new KeyValuePair<string, object?>("source", "upsert"));
        await Save(State, []);
        return summary;
    }

    public Task<NoteSummary[]> ListNotesAsync(CancellationToken ct = default)
        => Task.FromResult(State.Notes.Values.OrderByDescending(static n => n.UpdatedAtUtc).ToArray());

    private async Task<(StorageRef AudioRef, StorageRef NoteRef)> PersistRecordingAsync(
        string recordingId,
        byte[] audioBytes,
        string audioContentType,
        string markdown,
        CancellationToken ct)
    {
        var (mountLabel, storage) = await ResolvePrimaryStorageAsync(ct);
        var audioFileName = $"{recordingId}.wav";
        var noteFileName = $"{recordingId}.md";

        await storage.Write(WritePlan.WriteFile(new ItemId("notes"), audioFileName, audioBytes, ConflictPolicy.Overwrite), ct);
        await storage.Write(WritePlan.WriteFile(new ItemId("notes"), noteFileName, Encoding.UTF8.GetBytes(markdown), ConflictPolicy.Overwrite), ct);

        var audioRef = new StorageRef(StorageUri.For(mountLabel, $"notes/{audioFileName}"), MediaType: audioContentType);
        var noteRef = new StorageRef(StorageUri.For(mountLabel, $"notes/{noteFileName}"), MediaType: "text/markdown");
        return (audioRef, noteRef);
    }

    private async Task<(string Label, IStorage Storage)> ResolvePrimaryStorageAsync(CancellationToken ct)
    {
        var list = await mounts.ListAsync(Id.Brain, ct);
        if (list.Count == 0)
        {
            throw new InvalidOperationException("No storage mount is available to persist notes.");
        }

        var preferred = list.FirstOrDefault(static m => string.Equals(m.Label, "local", StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(static m => string.Equals(m.Label, "cloud", StringComparison.OrdinalIgnoreCase))
            ?? list[0];
        return (preferred.Label, preferred.Storage);
    }

    private static byte[] CombineChunks(List<byte[]> chunks)
    {
        var total = 0;
        foreach (var chunk in chunks)
        {
            total += chunk.Length;
        }

        var combined = new byte[total];
        var offset = 0;
        foreach (var chunk in chunks)
        {
            Buffer.BlockCopy(chunk, 0, combined, offset, chunk.Length);
            offset += chunk.Length;
        }

        return combined;
    }

    private static string ExtractTitle(string markdown, string? titleHint, string recordingId)
    {
        if (!string.IsNullOrWhiteSpace(titleHint))
        {
            return titleHint.Trim();
        }

        foreach (var rawLine in markdown.Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('#').Trim();
            if (!string.IsNullOrEmpty(line))
            {
                return line.Length > 80 ? line[..80] : line;
            }
        }

        return $"Note {recordingId}";
    }
}
