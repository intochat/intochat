using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// One step of a resumable archive import. A behavior script handles a step, then publishes the next one;
/// the behavior host's held cursor replays an unacknowledged step after a restart.
/// </summary>
[Signal("memory.archive-import-step")]
public sealed record ArchiveImportStep(
    string AttachmentId,
    string FileName,
    string ConversationKey,
    string Table,
    long AfterRowId,
    int Done,
    int Total) : Signal;

/// <summary>Published once when an archive import completes or fails.</summary>
[Signal("memory.archive-import-finished")]
public sealed record ArchiveImportFinished(
    string AttachmentId,
    string FileName,
    int Imported,
    string? Error) : Signal;
