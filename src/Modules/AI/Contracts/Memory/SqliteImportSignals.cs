using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>Emitted when a user or assistant requests importing a SQLite export (Calendar, Plaud, etc.) into RelateDB + Qdrant.</summary>
public sealed record SqliteImportRequested(
    string BrainId,
    string SourceKind,
    string SqlitePath,
    string Collection = "brain_memory") : Signal;

/// <summary>Emitted after the universal sqlite-importer behavior script finishes importing into RelateDB + Qdrant.</summary>
public sealed record SqliteImportCompleted(
    string BrainId,
    string SourceKind,
    string SqlitePath,
    int GraphNodesWritten,
    int VectorPointsUpserted) : Signal;
