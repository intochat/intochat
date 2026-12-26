using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Models;

[JsonConverter(typeof(JsonStringEnumConverter<FormFieldKind>))]
public enum FormFieldKind
{
    Text,
    Multiline,
    Secret,
    Number,
}

public sealed record FormInput(
    string Key,
    string Label,
    FormFieldKind Kind = FormFieldKind.Text,
    string? Value = null,
    string? Placeholder = null,
    int? MaxLength = null,
    bool IsReadOnly = false);

public sealed record FormValue(string Key, string Value);

public sealed record TabStripItem(string Id, string Label, string? Icon = null, string? Badge = null);

public sealed record ComboBoxOption(string Id, string Label, string? Icon = null, string? Subtitle = null);

public sealed record ListBoxItem(
    string Id,
    string Title,
    string? Subtitle = null,
    string? Group = null,
    string? Icon = null,
    string? Badge = null,
    string? BadgeTone = null);

[JsonConverter(typeof(JsonStringEnumConverter<ListSelectionMode>))]
public enum ListSelectionMode
{
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Wire enum member.")]
    Single,
    None,
}

public sealed record KanbanColumnItem(string Id, string Title, string? Icon = null, int? WipLimit = null);

public sealed record KanbanCardItem(string Id, string ColumnId, string Title, string? Subtitle = null, string? Tag = null, string? Assignee = null);

[JsonConverter(typeof(JsonStringEnumConverter<StepperStatus>))]
public enum StepperStatus
{
    Pending,
    Active,
    Done,
    Error,
    Skipped,
}

public sealed record StepperItem(string Id, string Label, StepperStatus Status = StepperStatus.Pending, string? Description = null);

public sealed record TreeItem(string Id, string Label, string? ParentId = null, string? Icon = null, bool IsFolder = false);

public sealed record LivePoint(string EventId, string Label, double Value);

public sealed record QueryTableColumn(string Id, string Title);

public sealed record QueryTableRow(string Id, IReadOnlyList<string> Cells);

public sealed record TableQuery(string Filter, string? SortBy, bool Descending, int Page, int PageSize = 50);

public sealed record TablePage(IReadOnlyList<IReadOnlyDictionary<string, string>> Rows, int Total);

public sealed record ModelChoice(
    string Id,
    string Label,
    string Section,
    string? Icon = null,
    IReadOnlyList<string>? Abilities = null,
    bool Available = true,
    string? Note = null,
    double? Progress = null);

[JsonConverter(typeof(JsonStringEnumConverter<CanvasShape>))]
public enum CanvasShape
{
    Rect,
    Diamond,
    Ellipse,
    Frame,
    Text,
    Note,
    Freedraw,
}

public sealed record CanvasElement(
    string Id,
    CanvasShape Shape,
    string Label,
    double X,
    double Y,
    double Width = 160,
    double Height = 64,
    string? Color = null);

public sealed record CanvasEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool Directed = true);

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

public sealed record DiffHunkEntry(string Header, IReadOnlyList<DiffLineEntry> Lines);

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
    IReadOnlyList<DiffDiagnosticEntry>? Diagnostics = null);

internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }

    public static bool Equal<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}
