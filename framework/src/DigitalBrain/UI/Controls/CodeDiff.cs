namespace DigitalBrain.UI.Controls;

public sealed record CodeDiffState
{
    [Showcase("""{"kind":"codeDiffView","key":"pr-diff","files":[{"path":"src/Auth/TokenService.cs","changeKind":"Modified","additions":2,"deletions":1,"hunks":[{"header":"@@ -14,3 +14,4 @@","lines":[{"kind":"Context","text":"public bool Validate(string token)","oldLine":14,"newLine":14},{"kind":"Removed","text":"    return token.Length > 0;","oldLine":15,"newLine":null},{"kind":"Added","text":"    ArgumentException.ThrowIfNullOrWhiteSpace(token);","oldLine":null,"newLine":15},{"kind":"Added","text":"    return token.Length >= 32;","oldLine":null,"newLine":16}]}],"diagnostics":[{"code":"CA1822","message":"Mark member as static","lineNumber":14,"severity":"Warning"}]}],"reviewRound":2,"maxRounds":3,"verdict":"Passed","comments":[{"id":"c-1","filePath":"src/Auth/TokenService.cs","lineNumber":16,"author":"@reviewer","body":"Length guard looks solid."}],"props":{"title":"Auth Review","splitMode":false,"isEnabled":true,"automationName":"Auth Review"}}""")]
    public IReadOnlyList<DiffFileEntry> Files { get; init; } = [];

    public int ReviewRound { get; init; } = 1;

    public int MaxRounds { get; init; } = 3;

    public DiffVerdict Verdict { get; init; } = DiffVerdict.Pending;

    public IReadOnlyList<DiffCommentEntry> Comments { get; init; } = [];

    public bool Equals(CodeDiffState? other) => other is not null && ReviewRound == other.ReviewRound && MaxRounds == other.MaxRounds
        && Verdict == other.Verdict && Files.SequenceEqual(other.Files) && Comments.SequenceEqual(other.Comments);

    public override int GetHashCode() => HashCode.Combine(ReviewRound, MaxRounds, Verdict, SequenceHash.Of(Files), SequenceHash.Of(Comments));
}

[ViewNode("codeDiffView")]
public sealed record CodeDiffView(
    string Key,
    IReadOnlyList<DiffFileEntry> Files,
    int ReviewRound,
    int MaxRounds,
    DiffVerdict Verdict,
    IReadOnlyList<DiffCommentEntry> Comments) : Node
{
    public bool Equals(CodeDiffView? other) => other is not null && Key == other.Key && ReviewRound == other.ReviewRound
        && MaxRounds == other.MaxRounds && Verdict == other.Verdict
        && Files.SequenceEqual(other.Files) && Comments.SequenceEqual(other.Comments);

    public override int GetHashCode() => HashCode.Combine(Key, ReviewRound, MaxRounds, Verdict, SequenceHash.Of(Files), SequenceHash.Of(Comments));
}
