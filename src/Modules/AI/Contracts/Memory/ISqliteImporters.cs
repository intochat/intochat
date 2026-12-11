using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

public sealed record ImportRecognition(
    bool Matched,
    string? ImporterId,
    int Total,
    string[] Tables,
    string Noun = "records")
{
    public string Explain(string file) => Matched
        ? $"Importing **{file}** into memory: {Total} {Noun}. I'll tell you when it's done."
        : $"I don't recognise **{file}** (found tables: {(Tables.Length == 0 ? "(none)" : string.Join(", ", Tables))}). Send Calendar's or Plaud's `.sqlite` export.";
}

[Signal("ai.sqlite.page-completed")]
public sealed record SqliteImportPageCompleted(
    string AttachmentId,
    string FileName,
    string ImporterId,
    string ConversationKey,
    string OwnerScriptId,
    int Done,
    int Total,
    bool HasMore) : Signal;

/// <summary>
/// Typed SQLite memory importer registry backing native <c>MemoryIngestionNeuron</c> bounded page-per-turn pumping.
/// </summary>
[NeuronAlias("ai.sqlite-importers"), DefaultNeuronType("ai.sqlite-importers"), DefaultNeuronKey(DefaultKey)]
public interface ISqliteImporters
{
    const string DefaultKey = "default";
    const string CalendarId = "calendar";
    const string PlaudId = "plaud";

    [ReadOnlyCall]
    Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default);

    Task<SqliteImportPageCompleted> ImportPage(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId = null,
        CancellationToken ct = default);

    Task<int> Import(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId = null,
        CancellationToken ct = default);
}
