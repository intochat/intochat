namespace DigitalBrain.UI.Commands;

[Signal("control.setDiff")]
public sealed record SetDiff(
    IReadOnlyList<DiffFileEntry> Files,
    int ReviewRound = 1,
    int MaxRounds = 3,
    string Verdict = "Pending") : Signal;

[Signal("control.addInlineComment")]
public sealed record AddInlineComment(string FilePath, int LineNumber, string Author, string Body) : Signal;

[Signal("control.diffUpdated")]
public sealed record DiffUpdated(int FileCount, int ReviewRound, int MaxRounds, DiffVerdict Verdict) : Signal;

[Signal("control.diffCommentAdded")]
public sealed record DiffCommentAdded(string Id, string FilePath, int LineNumber, string Author) : Signal;
