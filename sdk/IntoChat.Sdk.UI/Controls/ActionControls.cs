using System.Text.Json.Serialization;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Controls;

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
        ButtonKind? Kind = null,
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
        this.Kind = Kind;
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

    [JsonPropertyName("buttonKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonKind? Kind { get; init; }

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
        && Kind == other.Kind
        && Icon == other.Icon
        && Equals(Command, other.Command)
        && Equals(OnSelectItem, other.OnSelectItem)
        && Loading == other.Loading
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Label, Kind, Icon, Command, OnSelectItem, Loading, SequenceHash.Of(Items));
}

public sealed record DropDownButton : ActionControl
{
    [JsonConstructor]
    public DropDownButton(
        string Key,
        string Label,
        IReadOnlyList<MenuItemNode> Items,
        ButtonKind? Kind = null,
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
        this.Kind = Kind;
        this.Icon = Icon;
        this.OnSelectItem = OnSelectItem;
        this.Enabled = Enabled;
        this.Visible = Visible;
        this.Tooltip = Tooltip;
        this.Size = Size;
    }

    public string Label { get; init; }
    public IReadOnlyList<MenuItemNode> Items { get; init; }

    [JsonPropertyName("buttonKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonKind? Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSelectItem { get; init; }

    public bool Equals(DropDownButton? other) =>
        other is not null
        && base.Equals(other)
        && Label == other.Label
        && Kind == other.Kind
        && Icon == other.Icon
        && Equals(OnSelectItem, other.OnSelectItem)
        && SequenceHash.Equal(Items, other.Items);

    public override int GetHashCode() =>
        HashCode.Combine(base.GetHashCode(), Label, Kind, Icon, OnSelectItem, SequenceHash.Of(Items));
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
