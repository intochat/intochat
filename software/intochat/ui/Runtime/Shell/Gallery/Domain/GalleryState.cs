using System.Text.Json.Serialization;

namespace IntoChat.Apps.Gallery;

[Signal("gallery.open")]
public sealed record GalleryOpen(string? Page = null) : Signal;

[Signal("gallery.append")]
public sealed record GalleryAppend : Signal;

[Signal(GalleryPages.ShowcaseCommandSignal)]
public sealed record GalleryShowcaseCommand(string? Kind = null, string? OriginalSignal = null, string? ArgsJson = null) : Signal;

[Signal("gallery.filter")]
public sealed record GalleryFilter(string? Value = null) : Signal;

[Signal("gallery.clearLog")]
public sealed record GalleryClearLog : Signal;

[Signal("gallery.setDensity")]
public sealed record GallerySetDensity(string Density = "comfortable") : Signal;

[Signal("gallery.toggle")]
public sealed record GalleryToggle(bool? IsOn = null) : Signal;

[Signal("gallery.select-model")]
public sealed record GallerySelectModel(string? Id = null) : Signal;

[Signal("gallery.move-card")]
public sealed record GalleryMoveCard(string CardId = "", string ColumnId = "", int Index = 0) : Signal;

internal sealed record GalleryEvent(string Control, string Signal, string ArgsJson, DateTimeOffset At);

internal sealed record GalleryState
{
    public const int MaxLog = 50;

    public string Page { get; init; } = GalleryPages.First;
    public string SearchQuery { get; init; } = "";
    public string Density { get; init; } = "comfortable";
    public bool ControlledOn { get; init; }
    public string Model { get; init; } = GalleryPages.Models[0].Id;
    public int Appended { get; init; }
    public KanbanCardItem[] Cards { get; init; } = [.. GalleryPages.Cards];
    public GalleryEvent[] Log { get; init; } = [];

    [JsonIgnore]
    public bool LogBounded => Log.Length <= MaxLog;

    public GalleryState Logged(GalleryEvent entry) => this with { Log = [.. Log.Append(entry).TakeLast(MaxLog)] };

    public bool Equals(GalleryState? other) => other is not null && Page == other.Page && SearchQuery == other.SearchQuery && Density == other.Density
        && ControlledOn == other.ControlledOn && Model == other.Model
        && Appended == other.Appended && Log.SequenceEqual(other.Log) && Cards.SequenceEqual(other.Cards);

    public override int GetHashCode() => HashCode.Combine(Page, SearchQuery, Density, ControlledOn, Model, Appended, Log.Length);
}