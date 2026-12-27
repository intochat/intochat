using System.ComponentModel;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Nodes;

[JsonConverter(typeof(JsonStringEnumConverter<TextBoxKind>))]
public enum TextBoxKind
{
    Text,
    Search,
    Number,
    Secret,
    Multiline,
}

public sealed record TextBox : InputControl
{
    [JsonConstructor]
    public TextBox(
        string Key,
        string Label,
        TextBoxKind Kind = TextBoxKind.Text,
        string? Value = null,
        string? Placeholder = null,
        Command? OnSubmit = null,
        string? Helper = null,
        string? Error = null,
        bool LiveChange = false,
        bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Kind = Kind;
        this.Value = Value;
        this.Placeholder = Placeholder;
        this.OnSubmit = OnSubmit;
        this.Helper = Helper;
        this.Error = Error;
        this.LiveChange = LiveChange;
        this.Enabled = Enabled;
    }

    [JsonPropertyName("textBoxKind")]
    public TextBoxKind Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Placeholder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnSubmit { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShortcutHint { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sealed { get; init; }

    public TextBox Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Error = rule.Message } : this;
    }

    public TextBox Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { OnSubmit = ScreenCommands.Sends(signal) };

    public TextBox Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { OnSubmit = command };
    }

    public TextBox SendsOnChange<TSignal>(TSignal signal) where TSignal : Signal
        => this with { LiveChange = true, OnSubmit = ScreenCommands.Sends(signal) };
}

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

[JsonConverter(typeof(JsonStringEnumConverter<ControlSize>))]
public enum ControlSize
{
    Sm = 0,
    Md = 1,
    Lg = 2,
}

public static class ButtonTone
{
    public const string Neutral = "neutral";
    public const string Accent = "accent";
}

public sealed record Button : ActionControl
{
    [JsonConstructor]
    public Button(
        string Key,
        string Label,
        Command? Command = null,
        Intent? Intent = null,
        bool Enabled = true,
        string Tone = ButtonTone.Neutral,
        string AutomationName = "",
        string? Tooltip = null,
        bool Visible = true)
        : base(Key)
    {
        this.Label = Label;
        this.Command = OneActionOrDefault(Key, Command, Intent, "A button carries at most one of Command and Intent.");
        this.Intent = Intent;
        this.Enabled = Enabled;
        this.Tone = Tone;
        this.AutomationName = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
        this.Tooltip = Tooltip;
        this.Visible = Visible;
    }

    public string Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    public string Tone { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonPropertyName("buttonKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonKind? Kind { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Loading { get; init; }

    public Button Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Enabled = false, GuardReason = rule.Message } : this;
    }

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
        bool Visible = true)
        : base(Key)
    {
        this.Icon = Icon;
        this.Tooltip = Tooltip;
        this.Command = Button.OneActionOrDefault(Key, Command, Intent, "An icon button carries at most one of Command and Intent.");
        this.Intent = Intent;
        this.Enabled = Enabled;
        this.AutomationName = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;
        this.Visible = Visible;
    }

    public string Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Command { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Intent? Intent { get; init; }

    [JsonPropertyName("buttonKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonKind? Kind { get; init; }

    public IconButton Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Enabled = false, GuardReason = rule.Message } : this;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<IntentKind>))]
public enum IntentKind
{
    Copy,
    OpenWindow,
    OpenSettings,
}

public sealed record Intent([property: JsonPropertyName("intentKind")] IntentKind Kind, string? Arg = null);

public sealed record Toggle : InputControl
{
    [JsonConstructor]
    public Toggle(string Key, string Label, bool IsOn, Command OnToggle, string? Help = null, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.IsOn = IsOn;
        this.OnToggle = OnToggle;
        this.Help = Help;
        this.Enabled = Enabled;
    }

    public bool IsOn { get; init; }
    public Command OnToggle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Help { get; init; }
}

public sealed record CheckBox : InputControl
{
    [JsonConstructor]
    public CheckBox(string Key, string Label, bool IsOn, Command OnToggle, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.IsOn = IsOn;
        this.OnToggle = OnToggle;
        this.Enabled = Enabled;
    }

    public bool IsOn { get; init; }
    public Command OnToggle { get; init; }
}

public sealed record Slider : InputControl
{
    [JsonConstructor]
    public Slider(string Key, string Label, double Value, double Min, double Max, Command OnChange, double Step = 1, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.Value = Value;
        this.Min = Min;
        this.Max = Max;
        this.OnChange = OnChange;
        this.Step = Step;
        this.Enabled = Enabled;
    }

    public double Value { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public Command OnChange { get; init; }
    public double Step { get; init; }
}

public sealed record Select : InputControl
{
    [JsonConstructor]
    public Select(string Key, string Label, string? SelectedId, IReadOnlyList<ComboBoxOption> Options, Command OnSelect, bool Enabled = true)
        : base(Key)
    {
        this.Label = Label;
        this.SelectedId = SelectedId;
        this.Options = Options;
        this.OnSelect = OnSelect;
        this.Enabled = Enabled;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedId { get; init; }

    public IReadOnlyList<ComboBoxOption> Options { get; init; }
    public Command OnSelect { get; init; }

    public bool Equals(Select? other) =>
        other is not null
        && base.Equals(other)
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && Options.SequenceEqual(other.Options);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), SelectedId, Options.Count);
}

public sealed record Tabs(string Key, string? SelectedId, IReadOnlyList<TabStripItem> Items, Command OnSelect) : Node
{
    public bool Equals(Tabs? other) =>
        other is not null
        && Key == other.Key
        && SelectedId == other.SelectedId
        && Equals(OnSelect, other.OnSelect)
        && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(Key, SelectedId, Items.Count);
}

public sealed record Resolve(string PlanId);
