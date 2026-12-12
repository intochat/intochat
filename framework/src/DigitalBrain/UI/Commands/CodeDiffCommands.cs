namespace DigitalBrain.UI.Commands;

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
