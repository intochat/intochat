using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record MediaGridItem(string Id, string Title, string ThumbnailUri, string? Subtitle = null, Command? OnSelect = null);

public sealed record CallDockAction(string Key, string Icon, string Tooltip, string? Label = null, string Tone = "neutral", Command? Command = null);

public sealed record BrandIcon(string Key, string AssetId, double Size = 24, bool IsAppTile = false) : Node;

public sealed record MarkdrawCard(
    string Key,
    string DiagramId,
    long Revision,
    string SvgMarkup,
    Button? OpenAction = null) : Node;

public sealed record VoiceClipCard(
    string Key,
    string ClipId,
    string DurationLabel,
    string? TranscriptExcerpt,
    Command? OnPlay = null) : Node;

public sealed record MediaGrid(
    string Key,
    IReadOnlyList<MediaGridItem> Items,
    int Columns = 3) : Node
{
    public bool Equals(MediaGrid? other) =>
        other is not null
        && Key == other.Key
        && Columns == other.Columns
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, Columns, SequenceHash.Of(Items));
}

public sealed record CallDock(
    string Key,
    IReadOnlyList<CallDockAction> Actions) : Node
{
    public bool Equals(CallDock? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Actions, other.Actions);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Actions));
}
