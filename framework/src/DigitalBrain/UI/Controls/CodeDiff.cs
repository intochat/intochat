using System.Text.Json.Serialization;

namespace DigitalBrain.UI
{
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
}

namespace DigitalBrain.UI.Controls
{
    /// <summary>The state of a code diff neuron: changed files, review loop progress, verdict, and inline comments.</summary>
    public sealed record CodeDiffState
    {
        /// <summary>Changed files currently displayed in the diff viewer.</summary>
        [Showcase("""{"kind":"codeDiffView","key":"pr-diff","files":[{"path":"src/Auth/TokenService.cs","changeKind":"Modified","additions":2,"deletions":1,"hunks":[{"header":"@@ -14,3 +14,4 @@","lines":[{"kind":"Context","text":"public bool Validate(string token)","oldLine":14,"newLine":14},{"kind":"Removed","text":"    return token.Length > 0;","oldLine":15,"newLine":null},{"kind":"Added","text":"    ArgumentException.ThrowIfNullOrWhiteSpace(token);","oldLine":null,"newLine":15},{"kind":"Added","text":"    return token.Length >= 32;","oldLine":null,"newLine":16}]}],"diagnostics":[{"code":"CA1822","message":"Mark member as static","lineNumber":14,"severity":"Warning"}]}],"reviewRound":2,"maxRounds":3,"verdict":"Passed","comments":[{"id":"c-1","filePath":"src/Auth/TokenService.cs","lineNumber":16,"author":"@reviewer","body":"Length guard looks solid."}],"props":{"title":"Auth Review","splitMode":false,"isEnabled":true,"automationName":"Auth Review"}}""")]
        public IReadOnlyList<DiffFileEntry> Files { get; init; } = [];

        /// <summary>Current automated code review iteration (1-based).</summary>
        public int ReviewRound { get; init; } = 1;

        /// <summary>Maximum review iterations configured for the loop.</summary>
        public int MaxRounds { get; init; } = 3;

        /// <summary>Current review loop verdict.</summary>
        public DiffVerdict Verdict { get; init; } = DiffVerdict.Pending;

        /// <summary>Inline comments attached to files and lines.</summary>
        public IReadOnlyList<DiffCommentEntry> Comments { get; init; } = [];

        /// <inheritdoc />
        public bool Equals(CodeDiffState? other) => other is not null && ReviewRound == other.ReviewRound && MaxRounds == other.MaxRounds
            && Verdict == other.Verdict && Files.SequenceEqual(other.Files) && Comments.SequenceEqual(other.Comments);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(ReviewRound, MaxRounds, Verdict, SequenceHash.Of(Files), SequenceHash.Of(Comments));
    }

    /// <summary>What a code diff neuron draws: its key, changed files, review loop metadata, and inline comments.</summary>
    /// <param name="Key">The neuron's key, by which the client finds the control.</param>
    /// <param name="Files">Changed files with hunks and Roslyn diagnostics.</param>
    /// <param name="ReviewRound">Current review round (1-based).</param>
    /// <param name="MaxRounds">Maximum review rounds.</param>
    /// <param name="Verdict">Current review verdict.</param>
    /// <param name="Comments">Inline review comments.</param>
    [ViewNode("codeDiffView")]
    public sealed record CodeDiffView(
        string Key,
        IReadOnlyList<DiffFileEntry> Files,
        int ReviewRound,
        int MaxRounds,
        DiffVerdict Verdict,
        IReadOnlyList<DiffCommentEntry> Comments) : Node
    {
        /// <inheritdoc />
        public bool Equals(CodeDiffView? other) => other is not null && Key == other.Key && ReviewRound == other.ReviewRound
            && MaxRounds == other.MaxRounds && Verdict == other.Verdict
            && Files.SequenceEqual(other.Files) && Comments.SequenceEqual(other.Comments);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Key, ReviewRound, MaxRounds, Verdict, SequenceHash.Of(Files), SequenceHash.Of(Comments));
    }
}

namespace DigitalBrain.UI.Commands
{
    /// <summary>Replaces the multi-file diff, review round status, and verdict shown by a code diff control.</summary>
    /// <param name="Files">Changed files with hunks and optional diagnostics.</param>
    /// <param name="ReviewRound">Current review iteration (1-based).</param>
    /// <param name="MaxRounds">Maximum review iterations.</param>
    /// <param name="Verdict">Verdict string (Pending, Passed, Failed).</param>
    [Signal("control.setDiff")]
    public sealed record SetDiff(
        IReadOnlyList<DiffFileEntry> Files,
        int ReviewRound = 1,
        int MaxRounds = 3,
        string Verdict = "Pending") : Signal;

    /// <summary>Adds an inline review comment to a file and line in a code diff control.</summary>
    /// <param name="FilePath">Target file path.</param>
    /// <param name="LineNumber">1-based line number.</param>
    /// <param name="Author">Comment author.</param>
    /// <param name="Body">Comment body.</param>
    [Signal("control.addInlineComment")]
    public sealed record AddInlineComment(string FilePath, int LineNumber, string Author, string Body) : Signal;

    /// <summary>Published after the diff payload or review status is updated.</summary>
    /// <param name="FileCount">Number of changed files.</param>
    /// <param name="ReviewRound">Current review round.</param>
    /// <param name="MaxRounds">Maximum review rounds.</param>
    /// <param name="Verdict">Current review verdict.</param>
    [Signal("control.diffUpdated")]
    public sealed record DiffUpdated(int FileCount, int ReviewRound, int MaxRounds, DiffVerdict Verdict) : Signal;

    /// <summary>Published after an inline comment is added to a diff.</summary>
    /// <param name="Id">Generated comment identifier.</param>
    /// <param name="FilePath">Target file path.</param>
    /// <param name="LineNumber">Target line number.</param>
    /// <param name="Author">Comment author.</param>
    [Signal("control.diffCommentAdded")]
    public sealed record DiffCommentAdded(string Id, string FilePath, int LineNumber, string Author) : Signal;
}
