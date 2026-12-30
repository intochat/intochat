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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Selectable { get; init; }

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Failed = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sending = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ErrorText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Attachments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Node>? Actions = null,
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
        && Failed == other.Failed
        && Sending == other.Sending
        && ErrorText == other.ErrorText
        && Edited == other.Edited
        && Deleted == other.Deleted
        && IsEditing == other.IsEditing
        && EditSaveLabel == other.EditSaveLabel
        && Equals(OnEdit, other.OnEdit)
        && Equals(OnSaveEdit, other.OnSaveEdit)
        && Equals(OnCancelEdit, other.OnCancelEdit)
        && Equals(OnDelete, other.OnDelete)
        && SequenceHash.Equal(Content, other.Content)
        && SequenceHash.Equal(Attachments, other.Attachments)
        && SequenceHash.Equal(Actions, other.Actions);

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
        hash.Add(Failed);
        hash.Add(Sending);
        hash.Add(ErrorText);
        hash.Add(Edited);
        hash.Add(Deleted);
        hash.Add(IsEditing);
        hash.Add(EditSaveLabel);
        hash.Add(OnEdit);
        hash.Add(OnSaveEdit);
        hash.Add(OnCancelEdit);
        hash.Add(OnDelete);
        hash.Add(Content is null ? 0 : SequenceHash.Of(Content));
        hash.Add(Attachments is null ? 0 : SequenceHash.Of(Attachments));
        hash.Add(Actions is null ? 0 : SequenceHash.Of(Actions));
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
    string? SemanticsLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LoopMarker = null,
    bool AdaptThemeColors = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? ColorPalette = null) : Node
{
    public bool Equals(Lottie? other) =>
        other is not null
        && Key == other.Key
        && Source == other.Source
        && StateMarker == other.StateMarker
        && Width.Equals(other.Width)
        && Height.Equals(other.Height)
        && Loop == other.Loop
        && Autoplay == other.Autoplay
        && Speed.Equals(other.Speed)
        && FallbackIcon == other.FallbackIcon
        && SemanticsLabel == other.SemanticsLabel
        && LoopMarker == other.LoopMarker
        && AdaptThemeColors == other.AdaptThemeColors
        && DictionaryEqual(ColorPalette, other.ColorPalette);

    public override int GetHashCode() =>
        HashCode.Combine(Key, Source, StateMarker, LoopMarker, AdaptThemeColors, ColorPalette?.Count ?? 0);

    internal static bool DictionaryEqual(IReadOnlyDictionary<string, string>? left, IReadOnlyDictionary<string, string>? right)
    {
        if (ReferenceEquals(left, right)) { return true; }
        if (left is null || right is null || left.Count != right.Count) { return false; }
        foreach (var kv in left)
        {
            if (!right.TryGetValue(kv.Key, out var value) || !string.Equals(kv.Value, value, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }
}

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

public sealed record MascotOrbitalNode(
    string Key,
    string Eyebrow,
    string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle = null,
    bool Highlight = false,
    bool Checked = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSelect = null);

public sealed record MascotStage(
    string Key,
    string ActiveMascotId,
    string LottieAsset,
    string? StateMarker = "idle",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Caption = null,
    double HaloSize = 156,
    int TotalItems = 10,
    int ActiveIndex = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PrevLottieAsset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextLottieAsset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnPrev = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnNext = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MascotOrbitalNode>? OrbitalNodes = null,
    bool DockedExternally = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DockedCaption = null,
    bool AdaptThemeColors = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? ColorPalette = null) : Node
{
    public bool Equals(MascotStage? other) =>
        other is not null
        && Key == other.Key
        && ActiveMascotId == other.ActiveMascotId
        && LottieAsset == other.LottieAsset
        && StateMarker == other.StateMarker
        && Caption == other.Caption
        && HaloSize.Equals(other.HaloSize)
        && TotalItems == other.TotalItems
        && ActiveIndex == other.ActiveIndex
        && PrevLottieAsset == other.PrevLottieAsset
        && NextLottieAsset == other.NextLottieAsset
        && Equals(OnPrev, other.OnPrev)
        && Equals(OnNext, other.OnNext)
        && SequenceHash.Equal(OrbitalNodes, other.OrbitalNodes)
        && DockedExternally == other.DockedExternally
        && DockedCaption == other.DockedCaption
        && AdaptThemeColors == other.AdaptThemeColors
        && Lottie.DictionaryEqual(ColorPalette, other.ColorPalette);

    public override int GetHashCode() =>
        HashCode.Combine(Key, ActiveMascotId, LottieAsset, StateMarker, TotalItems, ActiveIndex, DockedExternally, AdaptThemeColors);
}

public sealed record FileEntryRow(
    string Key,
    string Name,
    bool IsFolder = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IconAsset = null,
    bool IsAppTile = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceBadge = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SizeLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModifiedLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActionLabel = null,
    bool Selected = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSelect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Intent? ActionIntent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnMenu = null) : Node;

public sealed record FileGridCard(
    string Key,
    string Name,
    bool IsFolder = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IconAsset = null,
    bool IsAppTile = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceBadge = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MetaLabel = null,
    bool Selected = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSelect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnMenu = null) : Node;
