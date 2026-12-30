using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Sdk.UI.Controls;

[JsonConverter(typeof(JsonStringEnumConverter<ButtonVariant>))]
public enum ButtonVariant
{
    Primary = 0,
    Secondary = 1,
    Soft = 2,
    Ghost = 3,
    DangerPrimary = 4,
    DangerSecondary = 5,
    Link = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter<IntentKind>))]
public enum IntentKind
{
    Copy,
    OpenWindow,
    OpenSettings,
    CloseWindow,
    OpenUrl,
}

public sealed record Intent([property: JsonPropertyName("intentKind")] IntentKind Kind, string? Arg = null);

public sealed record Button : ActionControl
{
    [JsonConstructor]
    public Button(
        string Key,
        string Label,
        Command? Command = null,
        Intent? Intent = null,
        bool Enabled = true,
        string AutomationName = "",
        string? Tooltip = null,
        bool Visible = true,
        ButtonVariant? Variant = null,
        string? Icon = null,
        bool Loading = false,
        bool Expand = false)
        : base(Key)
    {
        this.Label = Label;
        this.Command = OneActionOrDefault(Key, Command, Intent, "A button carries at most one of Command and Intent.");
        this.Intent = Intent;
        this.Enabled = Enabled;
        this.AutomationName = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
        this.Tooltip = Tooltip;
        this.Visible = Visible;
        this.Variant = Variant;
        this.Icon = Icon;
        this.Loading = Loading;
        this.Expand = Expand;
    }

    public string Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Loading { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Expand { get; init; }

    public Button Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Command = ScreenCommands.Sends(signal), Intent = null };

    public Button WithIntent(IntentKind kind, string? arg = null)
        => this with { Intent = new Intent(kind, arg), Command = null };

    internal static Command? OneActionOrDefault(string key, Command? command, Intent? intent, string message)
    {
        if (command is not null && intent is not null)
        {
            throw new ArgumentException(message, nameof(intent));
        }

        if (command is null && intent is null)
        {
            return ScreenCommands.Sends(new Clicked(key));
        }

        return command;
    }
}

public sealed record IconButton : ActionControl
{
    [JsonConstructor]
    public IconButton(
        string Key,
        string Icon,
        string Tooltip,
        Command? Command = null,
        Intent? Intent = null,
        bool Enabled = true,
        string AutomationName = "",
        bool Visible = true,
        ButtonVariant? Variant = null)
        : base(Key)
    {
        this.Icon = Icon;
        this.Tooltip = Tooltip;
        this.Command = Button.OneActionOrDefault(Key, Command, Intent, "An icon button carries at most one of Command and Intent.");
        this.Intent = Intent;
        this.Enabled = Enabled;
        this.AutomationName = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
        this.Visible = Visible;
        this.Variant = Variant;
    }

    public string Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    public IconButton Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Command = ScreenCommands.Sends(signal), Intent = null };
}

public sealed record MenuItemNode(
    string Id,
    string Label,
    string? Icon = null,
    string? Shortcut = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Danger = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DividerBefore = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false,
    IReadOnlyList<MenuItemNode>? Submenu = null,
    Command? Command = null)
{
    public bool Equals(MenuItemNode? other) =>
        other is not null
        && Id == other.Id
        && Label == other.Label
        && Icon == other.Icon
        && Shortcut == other.Shortcut
        && Danger == other.Danger
        && DividerBefore == other.DividerBefore
        && Disabled == other.Disabled
        && SequenceHash.Equal(Submenu, other.Submenu)
        && Equals(Command, other.Command);

    public override int GetHashCode() =>
        HashCode.Combine(Id, Label, Icon, Shortcut, Danger, DividerBefore, Disabled, Submenu is null ? 0 : SequenceHash.Of(Submenu));
}

public sealed record ButtonGroupItem(
    string Id,
    string Label,
    string? Icon = null,
    string? Tooltip = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Disabled = false);

public sealed record ToggleButton : ActionControl
{
    [JsonConstructor]
    public ToggleButton(
        string Key,
        string Label,
        bool IsPressed = false,
        string? Icon = null,
        Command? OnToggle = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null,
        ControlSize? Size = null,
        string AutomationName = "",
        Command? OnHover = null)
        : base(Key)
    {
        this.Label = Label;
        this.IsPressed = IsPressed;
        this.Icon = Icon;
        this.OnToggle = OnToggle;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
        this.Size = Size;
        this.AutomationName = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
        this.OnHover = OnHover;
    }

    public string Label { get; init; }
    public bool IsPressed { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnToggle { get; init; }
}

public sealed record SplitButton : ActionControl
{
    [JsonConstructor]
    public SplitButton(
        string Key,
        string Label,
        IReadOnlyList<MenuItemNode> Items,
        ButtonVariant? Variant = null,
        string? Icon = null,
        Command? Command = null,
        Command? OnSelectItem = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null,
        ControlSize? Size = null,
        bool Loading = false)
        : base(Key)
    {
        this.Label = Label;
        this.Items = Items;
        this.Variant = Variant;
        this.Icon = Icon;
        this.Command = Command;
        this.OnSelectItem = OnSelectItem;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
        this.Size = Size;
        this.Loading = Loading;
    }

    public string Label { get; init; }
    public IReadOnlyList<MenuItemNode> Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelectItem { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Loading { get; init; }

    public bool Equals(SplitButton? other) =>
        other is not null
        && base.Equals(other)
        && Label == other.Label
        && Variant == other.Variant
        && Icon == other.Icon
        && Equals(Command, other.Command)
        && Equals(OnSelectItem, other.OnSelectItem)
        && Loading == other.Loading
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Label, Variant, Icon, Command, OnSelectItem, Loading, SequenceHash.Of(Items));
}

public sealed record DropDownButton : ActionControl
{
    [JsonConstructor]
    public DropDownButton(
        string Key,
        string Label,
        IReadOnlyList<MenuItemNode> Items,
        ButtonVariant? Variant = null,
        string? Icon = null,
        Command? OnSelectItem = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null,
        ControlSize? Size = null)
        : base(Key)
    {
        this.Label = Label;
        this.Items = Items;
        this.Variant = Variant;
        this.Icon = Icon;
        this.OnSelectItem = OnSelectItem;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
        this.Size = Size;
    }

    public string Label { get; init; }
    public IReadOnlyList<MenuItemNode> Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelectItem { get; init; }

    public bool Equals(DropDownButton? other) =>
        other is not null
        && base.Equals(other)
        && Label == other.Label
        && Variant == other.Variant
        && Icon == other.Icon
        && Equals(OnSelectItem, other.OnSelectItem)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Label, Variant, Icon, OnSelectItem, SequenceHash.Of(Items));
}

public sealed record ButtonGroup : ActionControl
{
    [JsonConstructor]
    public ButtonGroup(
        string Key,
        IReadOnlyList<ButtonGroupItem> Items,
        string? SelectedId = null,
        Command? OnSelect = null,
        bool Enabled = true,
        bool Visible = true,
        string? Tooltip = null,
        ControlSize? Size = null)
        : base(Key)
    {
        this.Items = Items;
        this.SelectedId = SelectedId;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
        this.Size = Size;
    }

    public IReadOnlyList<ButtonGroupItem> Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    public bool Equals(ButtonGroup? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), SelectedId, OnSelect, SequenceHash.Of(Items));
}

public sealed record MenuFlyout : ActionControl
{
    [JsonConstructor]
    public MenuFlyout(
        string Key,
        IReadOnlyList<MenuItemNode> Items,
        Command? OnSelect = null,
        bool Open = false)
        : base(Key)
    {
        this.Items = Items;
        this.OnSelect = OnSelect;
        this.Open = Open;
    }

    public IReadOnlyList<MenuItemNode> Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelect { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Open { get; init; }

    public bool Equals(MenuFlyout? other) =>
        other is not null
        && base.Equals(other)
        && Open == other.Open
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Open, OnSelect, SequenceHash.Of(Items));
}

public sealed record HyperlinkPill : ActionControl
{
    [JsonConstructor]
    public HyperlinkPill(
        string Key,
        string Label,
        string? AppIcon,
        string? BrandAsset,
        Intent? Intent = null,
        Command? Command = null,
        bool InlineLink = false)
        : base(Key)
    {
        this.Label = Label;
        this.AppIcon = AppIcon;
        this.BrandAsset = BrandAsset;
        this.Intent = Intent;
        this.Command = Command;
        this.InlineLink = InlineLink;
    }

    public string Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppIcon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BrandAsset { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool InlineLink { get; init; }
}

public sealed record MenuAnchor(
    string Key,
    Node Trigger,
    IReadOnlyList<MenuItemNode> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnSelect = null) : Node
{
    public bool Equals(MenuAnchor? other) =>
        other is not null
        && Key == other.Key
        && Equals(Trigger, other.Trigger)
        && Equals(OnSelect, other.OnSelect)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, Trigger, OnSelect, SequenceHash.Of(Items));
}
