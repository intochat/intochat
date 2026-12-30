using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Controls;

public sealed record MediaGridItem(string Id, string Title, string ThumbnailUri, string? Subtitle = null, Command? OnSelect = null);

public sealed record CallDockAction(string Key, string Icon, string Tooltip, string? Label = null, string Tone = "neutral", Command? Command = null, Intent? Intent = null);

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
    Command? OnPlay = null,
    double Progress = 0.45,
    IReadOnlyList<double>? Waveform = null) : Node;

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


public sealed record ImageGalleryItem(string Uri, string? Caption = null, string? MediaType = null);

public sealed record ImageGalleryCard(
    string Key,
    IReadOnlyList<ImageGalleryItem> Images,
    string? Title = null,
    Command? OnOpenLightbox = null) : Node;

public sealed record VideoCard(
    string Key,
    string Src,
    string? Title = null,
    string? PosterUri = null,
    string? DurationLabel = null,
    Command? OnOpenInFilmCraft = null) : Node;

public sealed record EmbeddedAppCard(
    string Key,
    string AppId,
    string Title,
    [property: System.Text.Json.Serialization.JsonPropertyName("appKind")] string Kind = "artcraft",
    string? DocumentPath = null,
    double Height = 400,
    bool InteractiveByDefault = true,
    string? EmbedUrl = null,
    string? Subtitle = null,
    Command? OnExpand = null,
    Command? OnOpenFull = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Node? Content = null) : Node;
