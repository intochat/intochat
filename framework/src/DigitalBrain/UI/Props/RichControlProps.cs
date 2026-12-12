using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>One model choice shown in a chat composer's model picker.</summary>
/// <param name="Id">The canonical model id (e.g. "qwen3.5:4b", "gpt-5.4").</param>
/// <param name="Label">The clean display name for the person.</param>
/// <param name="Section">"local" or "cloud".</param>
/// <param name="Icon">The allowlisted brand icon key (e.g. "ollama"); null shows none.</param>
/// <param name="Abilities">Ability tags ("tools", "vision", "voice", "reasoning"); null when none.</param>
/// <param name="Available">False when the model cannot currently run (missing key or not installed).</param>
/// <param name="Note">Why an unavailable model cannot run; null when available.</param>
/// <param name="Progress">Optional download/install progress in [0, 1]; null when not installing.</param>
public sealed record ModelChoice(
    string Id,
    string Label,
    string Section,
    string? Icon = null,
    IReadOnlyList<string>? Abilities = null,
    bool Available = true,
    string? Note = null,
    double? Progress = null)
{
    /// <inheritdoc />
    public bool Equals(ModelChoice? other) => other is not null
        && Id == other.Id
        && Label == other.Label
        && Section == other.Section
        && Icon == other.Icon
        && Available == other.Available
        && Note == other.Note
        && Progress == other.Progress
        && SequenceEquals(Abilities, other.Abilities);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        Id, Label, Section, Icon, Available, Note, Progress,
        Abilities is null ? 0 : SequenceHash.Of(Abilities));

    private static bool SequenceEquals(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}

/// <summary>The props of a chat thread: what its parent decides. The thread owns the messages.</summary>
/// <param name="Placeholder">The composer's placeholder.</param>
/// <param name="CanSend">False draws the composer disabled (the parent is busy or paused).</param>
/// <param name="ActiveModelLabel">The model the next message goes to, as the user reads it, shown in the header model menu; null shows none.</param>
/// <param name="ActiveProviderIcon">The icon key of that model's brand; null shows none.</param>
/// <param name="Dictation">True offers dictation in the composer.</param>
/// <param name="Status">ready, working, paused or failed.</param>
/// <param name="Working">True draws the thread's stop button.</param>
/// <param name="EmptyText">The text drawn while the thread holds no message; null draws nothing.</param>
/// <param name="Error">An error no message carries, drawn under the messages; null draws none.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the child key.</param>
/// <param name="Models">The choices offered by the header model menu; null or empty hides the menu.</param>
/// <param name="ActiveModelId">The canonical id of the active model; null when unset.</param>
/// <param name="Conversation">The conversation neuron key (e.g. "conversations/c-...") to watch for streaming deltas; null disables delta watching.</param>
/// <param name="ReadAloud">True draws a read-aloud action on replies.</param>
/// <param name="TalkConversation">The conversation a call talks to; null hides the header call button.</param>
/// <param name="ActiveContextLabel">Optional active artifact/app context name rendered as a 28px chip above the composer; null hides the chip.</param>
/// <param name="Waiting">Optional docked waiting prompt node (e.g., a ChoiceCardNode) rendered above the composer.</param>
/// <param name="Title">Who the thread is with, drawn in its header; null falls back to AutomationName, then "Chat".</param>
/// <param name="Presence">The line under the title (for example "online"); null draws none.</param>
/// <param name="AvatarKind">How the header avatar is drawn: "agent", "person", "room" or "squad"; null draws initials.</param>
public sealed record ChatThreadProps(string Placeholder = "Message", bool CanSend = true, string? ActiveModelLabel = null, string? ActiveProviderIcon = null,
    bool Dictation = false, string Status = "ready", bool Working = false, string? EmptyText = null, ChatThreadError? Error = null,
    bool IsEnabled = true, string? AutomationName = null, IReadOnlyList<ModelChoice>? Models = null, string? ActiveModelId = null,
    string? Conversation = null, bool ReadAloud = false, string? TalkConversation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ActiveContextLabel = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Node? Waiting = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Presence = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? AvatarKind = null)
    : ControlProps(IsEnabled, AutomationName)
{
    /// <summary>The reason a failed message draws when it carries none.</summary>
    public const string NoAnswer = "The model did not answer.";

    /// <summary>The most messages a thread draws; older ones stay held but are not drawn.</summary>
    public const int MaxDrawnMessages = 100;

    /// <summary>The most characters of message text a thread draws in all.</summary>
    public const int MaxDrawnChars = 1_000_000;

    /// <summary>The key of the thread's composer node.</summary>
    public const string ComposerKey = "composer";

    /// <summary>The key of the composer's per-conversation model picker target.</summary>
    public const string SelectModelKey = "composer-model";

    /// <summary>The key of the composer's pin-default model picker target.</summary>
    public const string PinModelKey = "composer-model-default";

    /// <summary>The key of the thread's stop button.</summary>
    public const string StopKey = "stop";

    /// <summary>The key of the error line's retry button.</summary>
    public const string ErrorRetryKey = "error-action";

    /// <summary>The key of a message's retry button.</summary>
    public static string RetryKeyOf(string id) => $"retry:{id}";

    /// <summary>The key of a completed reply's regenerate button.</summary>
    public static string RegenerateKeyOf(string id) => $"regenerate:{id}";

    /// <inheritdoc />
    public bool Equals(ChatThreadProps? other) => other is not null
        && IsEnabled == other.IsEnabled
        && AutomationName == other.AutomationName
        && Placeholder == other.Placeholder
        && CanSend == other.CanSend
        && ActiveModelLabel == other.ActiveModelLabel
        && ActiveProviderIcon == other.ActiveProviderIcon
        && Dictation == other.Dictation
        && Status == other.Status
        && Working == other.Working
        && EmptyText == other.EmptyText
        && Equals(Error, other.Error)
        && ActiveModelId == other.ActiveModelId
        && Conversation == other.Conversation
        && ReadAloud == other.ReadAloud
        && TalkConversation == other.TalkConversation
        && ActiveContextLabel == other.ActiveContextLabel
        && Equals(Waiting, other.Waiting)
        && Title == other.Title
        && Presence == other.Presence
        && AvatarKind == other.AvatarKind
        && SequenceEquals(Models, other.Models);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsEnabled);
        hash.Add(AutomationName);
        hash.Add(Placeholder);
        hash.Add(CanSend);
        hash.Add(ActiveModelLabel);
        hash.Add(ActiveProviderIcon);
        hash.Add(Dictation);
        hash.Add(Status);
        hash.Add(Working);
        hash.Add(EmptyText);
        hash.Add(Error);
        hash.Add(ActiveModelId);
        hash.Add(Conversation);
        hash.Add(ReadAloud);
        hash.Add(TalkConversation);
        hash.Add(ActiveContextLabel);
        hash.Add(Waiting);
        if (Models is not null) { hash.Add(SequenceHash.Of(Models)); }
        return hash.ToHashCode();
    }

    private static bool SequenceEquals(IReadOnlyList<ModelChoice>? a, IReadOnlyList<ModelChoice>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}


/// <summary>The shape kind of an element on a <see cref="Controls.CanvasView"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CanvasShape>))]
public enum CanvasShape
{
    /// <summary>A rectangle or rounded card.</summary>
    Rect,

    /// <summary>A decision diamond.</summary>
    Diamond,

    /// <summary>An ellipse or circle.</summary>
    Ellipse,

    /// <summary>A grouping frame or subgraph container.</summary>
    Frame,

    /// <summary>A standalone text label.</summary>
    Text,

    /// <summary>A sticky note.</summary>
    Note,

    /// <summary>A freehand stroke placeholder.</summary>
    Freedraw,
}

/// <summary>A shape element placed on a <see cref="Controls.CanvasView"/>.</summary>
/// <param name="Id">Unique element identifier.</param>
/// <param name="Shape">Geometric shape kind.</param>
/// <param name="Label">Display label drawn inside or beside the shape.</param>
/// <param name="X">Canvas X coordinate.</param>
/// <param name="Y">Canvas Y coordinate.</param>
/// <param name="Width">Element width in canvas units.</param>
/// <param name="Height">Element height in canvas units.</param>
/// <param name="Color">Optional stroke or accent hex color.</param>
public sealed record CanvasElement(
    string Id,
    CanvasShape Shape,
    string Label,
    double X,
    double Y,
    double Width = 160,
    double Height = 64,
    string? Color = null);

/// <summary>A connector edge between two elements on a <see cref="Controls.CanvasView"/>.</summary>
/// <param name="Id">Unique edge identifier.</param>
/// <param name="FromNodeId">Source element identifier.</param>
/// <param name="ToNodeId">Target element identifier.</param>
/// <param name="Label">Optional edge label.</param>
/// <param name="Directed">True to draw an arrowhead toward <paramref name="ToNodeId"/>.</param>
public sealed record CanvasEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool Directed = true);

/// <summary>The refusal reasons of commands routed to a canvas control.</summary>
public static class CanvasRefusals
{
    /// <summary>An update's <c>expectedRevision</c> did not match the canvas revision.</summary>
    public const string RevisionConflict = "control.revisionConflict";

    /// <summary>A referenced node id does not exist on the canvas.</summary>
    public const string UnknownNode = "control.unknownNode";

    /// <summary>A Mermaid source string could not be parsed into any nodes.</summary>
    public const string InvalidMermaid = "control.invalidMermaid";
}

/// <summary>The props of a canvas control: what its parent decides.</summary>
/// <param name="Title">Canvas header title.</param>
/// <param name="Document">Logical document path displayed in the header.</param>
/// <param name="ShowGrid">True to draw the background grid.</param>
/// <param name="IsEnabled">False draws the canvas read-only; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
/// <param name="SelectedElementId">Set when the parent owns the selection; null leaves selection to the canvas.</param>
public sealed record CanvasProps(
    string Title = "Canvas",
    string Document = "/work/architecture.markdraw",
    bool ShowGrid = true,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedElementId = null)
    : ControlProps(IsEnabled, AutomationName);

/// <summary>Review verdict of a code review loop shown in a <see cref="Controls.CodeDiffView"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DiffVerdict>))]
public enum DiffVerdict
{
    /// <summary>Review is in progress or awaiting checks.</summary>
    Pending,

    /// <summary>Review passed all checks.</summary>
    Passed,

    /// <summary>Review found issues requiring another iteration.</summary>
    Failed,
}

/// <summary>How a file changed in a diff.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DiffFileChangeKind>))]
public enum DiffFileChangeKind
{
    /// <summary>Existing file was modified.</summary>
    Modified,

    /// <summary>New file was added.</summary>
    Added,

    /// <summary>Existing file was deleted.</summary>
    Deleted,

    /// <summary>Existing file was renamed.</summary>
    Renamed,
}

/// <summary>Line change kind inside a diff hunk.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DiffLineKind>))]
public enum DiffLineKind
{
    /// <summary>Unchanged context line.</summary>
    Context,

    /// <summary>Added line (<c>+</c>).</summary>
    Added,

    /// <summary>Removed line (<c>-</c>).</summary>
    Removed,
}

/// <summary>Severity of an inline Roslyn diagnostic marker.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DiffDiagnosticSeverity>))]
public enum DiffDiagnosticSeverity
{
    /// <summary>Informational diagnostic.</summary>
    Info,

    /// <summary>Compiler or analyzer warning.</summary>
    Warning,

    /// <summary>Compiler or analyzer error.</summary>
    Error,
}

/// <summary>One line inside a <see cref="DiffHunkEntry"/>.</summary>
/// <param name="Kind">Line change kind.</param>
/// <param name="Text">Line source text without the leading <c>+</c>/<c>-</c> prefix.</param>
/// <param name="OldLine">1-based line number in the old file, or null for added lines.</param>
/// <param name="NewLine">1-based line number in the new file, or null for removed lines.</param>
public sealed record DiffLineEntry(DiffLineKind Kind, string Text, int? OldLine = null, int? NewLine = null);

/// <summary>One unified or split hunk inside a <see cref="DiffFileEntry"/>.</summary>
/// <param name="Header">Hunk header (for example <c>@@ -12,4 +12,6 @@</c>).</param>
/// <param name="Lines">Lines in this hunk.</param>
public sealed record DiffHunkEntry(string Header, IReadOnlyList<DiffLineEntry> Lines)
{
    /// <inheritdoc />
    public bool Equals(DiffHunkEntry? other) => other is not null && Header == other.Header && Lines.SequenceEqual(other.Lines);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Header, SequenceHash.Of(Lines));
}

/// <summary>A Roslyn diagnostic marker anchored to a line in a diff file.</summary>
/// <param name="Code">Diagnostic code (for example <c>CS0168</c> or <c>CA1822</c>).</param>
/// <param name="Message">Diagnostic message.</param>
/// <param name="LineNumber">1-based target line number.</param>
/// <param name="Severity">Diagnostic severity.</param>
public sealed record DiffDiagnosticEntry(
    string Code,
    string Message,
    int LineNumber,
    DiffDiagnosticSeverity Severity = DiffDiagnosticSeverity.Warning);

/// <summary>An inline review comment anchored to a file and line.</summary>
/// <param name="Id">Unique comment identifier.</param>
/// <param name="FilePath">File path the comment belongs to.</param>
/// <param name="LineNumber">1-based line number in the file.</param>
/// <param name="Author">Comment author display name or agent handle.</param>
/// <param name="Body">Comment markdown or plain text.</param>
public sealed record DiffCommentEntry(string Id, string FilePath, int LineNumber, string Author, string Body);

/// <summary>One changed file inside a <see cref="Controls.CodeDiffView"/>.</summary>
/// <param name="Path">Repository-relative file path.</param>
/// <param name="ChangeKind">File change kind.</param>
/// <param name="Additions">Added line count.</param>
/// <param name="Deletions">Deleted line count.</param>
/// <param name="Hunks">Hunks for this file.</param>
/// <param name="Diagnostics">Optional Roslyn diagnostic markers for this file.</param>
public sealed record DiffFileEntry(
    string Path,
    DiffFileChangeKind ChangeKind,
    int Additions,
    int Deletions,
    IReadOnlyList<DiffHunkEntry> Hunks,
    IReadOnlyList<DiffDiagnosticEntry>? Diagnostics = null)
{
    /// <inheritdoc />
    public bool Equals(DiffFileEntry? other) => other is not null && Path == other.Path && ChangeKind == other.ChangeKind
        && Additions == other.Additions && Deletions == other.Deletions && Hunks.SequenceEqual(other.Hunks)
        && (Diagnostics is null ? other.Diagnostics is null : other.Diagnostics is not null && Diagnostics.SequenceEqual(other.Diagnostics));

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Path, ChangeKind, Additions, Deletions, SequenceHash.Of(Hunks),
        Diagnostics is null ? 0 : SequenceHash.Of(Diagnostics));
}

/// <summary>The props of a code diff control: what its parent decides.</summary>
/// <param name="Title">Diff viewer header title.</param>
/// <param name="SplitMode">True to prefer side-by-side split view; false for unified view.</param>
/// <param name="IsEnabled">False draws the control read-only; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the title.</param>
public sealed record CodeDiffProps(
    string Title = "Code Diff",
    bool SplitMode = false,
    bool IsEnabled = true,
    string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName);
