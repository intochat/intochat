using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Sdk.UI.Controls;

public sealed record Heading(string Value, int Level = 2, string? Subtitle = null) : Node;

public sealed record Text(string Value) : Node
{
    public string Tone { get; init; } = "neutral";
    public bool Tabular { get; init; }
    public bool Mono { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; init; }
}

public sealed record Badge(string Label, string Tone = "neutral", string? Icon = null) : Node;

public sealed record StatusPill(
    [property: JsonPropertyName("statusKind")] StatusKind Kind,
    string Label,
    string? Icon = null) : Node;

public sealed record Markdown(string Value, bool Editorial = false) : Node;

public sealed record EmptyState(
    string Title,
    string? Body = null,
    IReadOnlyList<Button>? Suggestions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LottieSource = null,
    bool Framed = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null) : Node
{
    public bool Equals(EmptyState? other) =>
        other is not null
        && Title == other.Title
        && Body == other.Body
        && LottieSource == other.LottieSource
        && Framed == other.Framed
        && Icon == other.Icon
        && SequenceHash.Equal(Suggestions, other.Suggestions);

    public override int GetHashCode() => HashCode.Combine(Title, Body, LottieSource, Framed, Icon, Suggestions?.Count ?? 0);
}

public sealed record CodeBlock(
    string Code,
    string Language = "text",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    bool ShowLineNumbers = true,
    bool AllowCopy = true,
    double MaxHeight = 360,
    bool IsDiff = false) : Node;

public sealed record ListItem(
    string Key,
    string Title,
    string? Subtitle = null,
    string? Icon = null,
    string? BrandAsset = null,
    string? TrailingBadge = null,
    string TrailingTone = "neutral",
    bool Selected = false,
    Command? OnSelect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Intent? Intent = null,
    bool Compact = false,
    bool CaretIndicator = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnTrailingAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TrailingActionIcon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TrailingActionTooltip = null) : Node;

public sealed record ChatBubble(
    string Key,
    string Role,
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AuthorName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BrandAsset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModelLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CopyText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Node>? Content = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Edited = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Deleted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsEditing = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EditSaveLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSaveEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnCancelEdit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnDelete = null) : Node
{
    public bool Equals(ChatBubble? other) =>
        other is not null
        && Key == other.Key
        && Role == other.Role
        && Text == other.Text
        && AuthorName == other.AuthorName
        && BrandAsset == other.BrandAsset
        && ModelLabel == other.ModelLabel
        && CopyText == other.CopyText
        && Edited == other.Edited
        && Deleted == other.Deleted
        && IsEditing == other.IsEditing
        && EditSaveLabel == other.EditSaveLabel
        && Equals(OnEdit, other.OnEdit)
        && Equals(OnSaveEdit, other.OnSaveEdit)
        && Equals(OnCancelEdit, other.OnCancelEdit)
        && Equals(OnDelete, other.OnDelete)
        && SequenceHash.Equal(Content, other.Content);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Key);
        hash.Add(Role);
        hash.Add(Text);
        hash.Add(AuthorName);
        hash.Add(BrandAsset);
        hash.Add(ModelLabel);
        hash.Add(CopyText);
        hash.Add(Edited);
        hash.Add(Deleted);
        hash.Add(IsEditing);
        hash.Add(EditSaveLabel);
        hash.Add(OnEdit);
        hash.Add(OnSaveEdit);
        hash.Add(OnCancelEdit);
        hash.Add(OnDelete);
        hash.Add(Content is null ? 0 : SequenceHash.Of(Content));
        return hash.ToHashCode();
    }
}

public sealed record Banner(
    string Key,
    string Message,
    string Tone = "info",
    string? Title = null,
    Button? Action = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnDismiss = null) : Node;

public sealed record ProgressBar(
    string Key,
    double? Value = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null,
    bool ShowLabel = true,
    string Tone = "accent",
    double Height = 6,
    bool Animate = true) : Node;

public sealed record ProgressRing(
    string Key,
    double Size = 24,
    double? Value = null,
    string Tone = "accent",
    double? StrokeWidth = null,
    bool Animate = true) : Node;

public sealed record Toast(
    string Key,
    string Message,
    string Tone = "done",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActionLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnDismiss = null,
    double? Progress = null) : Node;

public sealed record InfoBadge(
    int? Count = null,
    int MaxCount = 99,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null,
    string Tone = "accent") : Node;

public sealed record BrandAvatar(
    string Monogram = "IC|",
    double Size = 32) : Node;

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

public sealed record KeyCap(string Label, bool Flat = false, IReadOnlyList<string>? Keys = null) : Node
{
    public bool Equals(KeyCap? other) =>
        other is not null
        && Label == other.Label
        && Flat == other.Flat
        && SequenceHash.Equal(Keys, other.Keys);

    public override int GetHashCode() => HashCode.Combine(Label, Flat, Keys is null ? 0 : SequenceHash.Of(Keys));
}
