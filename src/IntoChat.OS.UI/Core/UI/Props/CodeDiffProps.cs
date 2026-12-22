using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[JsonConverter(typeof(JsonStringEnumConverter<DiffVerdict>))]
public enum DiffVerdict
{
    Pending,
    Passed,
    Failed,
}

[JsonConverter(typeof(JsonStringEnumConverter<DiffFileChangeKind>))]
public enum DiffFileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
}

[JsonConverter(typeof(JsonStringEnumConverter<DiffLineKind>))]
public enum DiffLineKind
{
    Context,
    Added,
    Removed,
}

[JsonConverter(typeof(JsonStringEnumConverter<DiffDiagnosticSeverity>))]
public enum DiffDiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record DiffLineEntry(DiffLineKind Kind, string Text, int? OldLine = null, int? NewLine = null);

public sealed record DiffHunkEntry(string Header, IReadOnlyList<DiffLineEntry> Lines)
{
    public bool Equals(DiffHunkEntry? other) => other is not null && Header == other.Header && Lines.SequenceEqual(other.Lines);
    public override int GetHashCode() => HashCode.Combine(Header, SequenceHash.Of(Lines));
}

public sealed record DiffDiagnosticEntry(
    string Code,
    string Message,
    int LineNumber,
    DiffDiagnosticSeverity Severity = DiffDiagnosticSeverity.Warning);

public sealed record DiffCommentEntry(string Id, string FilePath, int LineNumber, string Author, string Body);

public sealed record DiffFileEntry(
    string Path,
    DiffFileChangeKind ChangeKind,
    int Additions,
    int Deletions,
    IReadOnlyList<DiffHunkEntry> Hunks,
    IReadOnlyList<DiffDiagnosticEntry>? Diagnostics = null)
{
    public bool Equals(DiffFileEntry? other) => other is not null && Path == other.Path && ChangeKind == other.ChangeKind
        && Additions == other.Additions && Deletions == other.Deletions && Hunks.SequenceEqual(other.Hunks)
        && SequenceHash.Equal(Diagnostics, other.Diagnostics);

    public override int GetHashCode() => HashCode.Combine(Path, ChangeKind, Additions, Deletions, SequenceHash.Of(Hunks),
        Diagnostics is null ? 0 : SequenceHash.Of(Diagnostics));
}

public sealed record CodeDiffProps(
    string Title = "Code Diff",
    bool SplitMode = false,
    bool IsEnabled = true,
    string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName);
