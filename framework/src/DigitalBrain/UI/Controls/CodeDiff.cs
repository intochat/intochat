namespace DigitalBrain.UI.Controls;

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
