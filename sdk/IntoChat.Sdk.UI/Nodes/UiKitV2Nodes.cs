using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record MasterDetail(
    string Key,
    IReadOnlyList<Node> Master,
    IReadOnlyList<Node> Detail,
    double MasterWidth = 340,
    string? SearchKey = null,
    string? SearchValue = null,
    string? SearchPlaceholder = null,
    Command? OnSearch = null) : Node
{
    public bool Equals(MasterDetail? other) =>
        other is not null
        && Key == other.Key
        && SequenceHash.Equal(Master, other.Master)
        && SequenceHash.Equal(Detail, other.Detail)
        && MasterWidth.Equals(other.MasterWidth)
        && SearchKey == other.SearchKey
        && SearchValue == other.SearchValue
        && SearchPlaceholder == other.SearchPlaceholder
        && Equals(OnSearch, other.OnSearch);

    public override int GetHashCode() => HashCode.Combine(Key, SequenceHash.Of(Master), SequenceHash.Of(Detail), MasterWidth, SearchKey);
}

public sealed record ListItem(
    string Key,
    string Title,
    string? Subtitle = null,
    string? Icon = null,
    string? BrandAsset = null,
    string? TrailingBadge = null,
    string TrailingTone = "neutral",
    bool Selected = false,
    Command? OnSelect = null) : Node;

public sealed record SettingRow(
    string Key,
    string Title,
    Node Control,
    string? Description = null,
    string? Icon = null) : Node;

public sealed record InlineSave : InputControl
{
    [JsonConstructor]
    public InlineSave(
        string Key,
        string Label,
        string Value = "",
        string? Placeholder = null,
        Command? OnSave = null,
        bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.OnSave = OnSave;
        this.Enabled = Enabled;
    }

    public string Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSave { get; init; }
}

public sealed record Banner(
    string Key,
    string Message,
    string Tone = "info",
    string? Title = null,
    Button? Action = null) : Node;

public sealed record Lottie(
    string Key,
    string Source,
    string? StateMarker = null,
    double Width = 48,
    double Height = 48,
    bool Loop = true,
    bool Autoplay = true,
    double Speed = 1.0,
    string? FallbackIcon = null,
    string? SemanticsLabel = null) : Node;

public sealed record Viewport(
    string Key,
    string StudioId,
    string EmbedUrl,
    string? DocumentPath = null,
    bool AllowPopOut = true) : Node;
