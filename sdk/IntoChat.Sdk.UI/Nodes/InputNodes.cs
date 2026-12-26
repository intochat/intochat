using System.ComponentModel;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Screens;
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

public sealed record TextBox(
    string Key,
    string Label,
    [property: JsonPropertyName("textBoxKind")] TextBoxKind Kind = TextBoxKind.Text,
    string? Value = null,
    string? Placeholder = null,
    Command? OnSubmit = null,
    string? Helper = null,
    string? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool LiveChange = false,
    [property: DefaultValue(true)] bool Enabled = true) : Node
{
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

public sealed record Button(
    string Key,
    string Label,
    Command? Command = null,
    Intent? Intent = null,
    bool Enabled = true,
    string Tone = ButtonTone.Neutral,
    string AutomationName = "",
    string? Tooltip = null,
    [property: DefaultValue(true)] bool Visible = true) : Node
{
    public Command? Command { get; init; } = OneAction(Command, Intent, "A button carries exactly one of Command and Intent.");
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ControlSize? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Loading { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GuardReason { get; init; }

    public Button Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Enabled = false, GuardReason = rule.Message } : this;
    }

    public Button Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Command = ScreenCommands.Sends(signal), Intent = null };

    public Button WithIntent(IntentKind kind, string? arg = null)
        => this with { Intent = new Intent(kind, arg), Command = null };

    internal static Command? OneAction(Command? command, Intent? intent, string message)
        => (command is null) != (intent is null) ? command : throw new ArgumentException(message, nameof(intent));
}

public sealed record IconButton(
    string Key,
    string Icon,
    string Tooltip,
    Command? Command = null,
    Intent? Intent = null,
    bool Enabled = true,
    string AutomationName = "",
    [property: DefaultValue(true)] bool Visible = true) : Node
{
    public Command? Command { get; init; } = Button.OneAction(Command, Intent, "An icon button carries exactly one of Command and Intent.");
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;

    public IconButton Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Enabled = false } : this;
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

public sealed record Toggle(string Key, string Label, bool IsOn, Command OnToggle, string? Help = null, bool Enabled = true) : Node;

public sealed record CheckBox(string Key, string Label, bool IsOn, Command OnToggle, bool Enabled = true) : Node;

public sealed record Slider(string Key, string Label, double Value, double Min, double Max, Command OnChange, double Step = 1, bool Enabled = true) : Node;

public sealed record Select(string Key, string Label, string? SelectedId, IReadOnlyList<ComboBoxOption> Options, Command OnSelect, bool Enabled = true) : Node
{
    public bool Equals(Select? other) =>
        other is not null
        && Key == other.Key
        && Label == other.Label
        && SelectedId == other.SelectedId
        && Enabled == other.Enabled
        && Equals(OnSelect, other.OnSelect)
        && Options.SequenceEqual(other.Options);

    public override int GetHashCode() => HashCode.Combine(Key, SelectedId, Options.Count);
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
