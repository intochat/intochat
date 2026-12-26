using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using IntoChat.Rules;

namespace IntoChat.Sdk.UI.Nodes;

[JsonConverter(typeof(JsonStringEnumConverter<FieldKind>))]
public enum FieldKind
{
    Text,
    Search,
    Number,
    Password,
    Secret,
    Suggest,
    Multiline,
}

public sealed record Field(
    string Key,
    string Name,
    [property: JsonPropertyName("fieldKind")] FieldKind Kind,
    string? Placeholder = null,
    Command? OnSubmit = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Helper { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LiveChange { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InlineSaveState { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InlineSaveLabel { get; init; }

    public Field Keyed(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return this with { Key = key };
    }

    public Field Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Error = rule.Message } : this;
    }

    public Field Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { OnSubmit = ScreenCommands.Sends(signal) };

    public Field Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { OnSubmit = command };
    }

    public Field SendsOnChange<TSignal>(TSignal signal) where TSignal : Signal
        => this with { LiveChange = true, OnSubmit = ScreenCommands.Sends(signal) };

    public Field SendsOnChange(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { LiveChange = true, OnSubmit = command };
    }

    public Field InlineSave(string state = "dirty", string saveLabel = "Save")
        => this with
        {
            InlineSaveState = string.IsNullOrWhiteSpace(state) ? "idle" : state.Trim(),
            InlineSaveLabel = string.IsNullOrWhiteSpace(saveLabel) ? "Save" : saveLabel.Trim(),
        };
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
    [Showcase("""{"kind":"button","key":"save","label":"Save","command":{"target":".","signal":"Saved"},"tone":"accent","automationName":"Save"}""")]
    [Showcase("""{"kind":"button","key":"copy","label":"Copy link","intent":{"intentKind":"Copy","arg":"https://example.com"},"automationName":"Copy link","tooltip":"Copies the link"}""")]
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
    [JsonConstructor]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by System.Text.Json deserialization.")]
    private Button(string key, string label, Command? command, Intent? intent, bool enabled, string tone, string automationName, string? tooltip, bool visible, Command? legacyEmit)
        : this(key, label, command ?? legacyEmit, intent, enabled, tone ?? ButtonTone.Neutral, automationName ?? "", tooltip, visible)
    {
    }

    [JsonInclude, JsonPropertyName("emit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Instance member required by JsonConstructor parameter binding.")]
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Bound by JsonConstructor for legacy wire views.")]
    private Command? LegacyEmit => null;

    public Command? Command { get; init; } = OneAction(Command, Intent, "A button carries exactly one of Command and Intent.");
    public string AutomationName { get; init; } = string.IsNullOrEmpty(AutomationName) ? Key : AutomationName;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    public bool Small { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ButtonVariant? Variant { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ControlSize? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Loading { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Node? Leading { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Node? Trailing { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GuardReason { get; init; }

    public Button Keyed(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return this with { Key = key };
    }

    public Button Shortcut(string keys)
        => this with { Trailing = string.IsNullOrWhiteSpace(keys) ? null : new KeyCap(keys.Trim(), Flat: true) };

    public Button Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { Enabled = false, GuardReason = rule.Message } : this;
    }

    public Button Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Command = ScreenCommands.Sends(signal), Intent = null };

    public Button Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { Command = command, Intent = null };
    }

    public Button WithIntent(IntentKind kind, string? arg = null)
        => this with { Intent = new Intent(kind, arg), Command = null };

    internal static Command? OneAction(Command? command, Intent? intent, string message)
        => (command is null) != (intent is null) ? command : throw new ArgumentException(message, nameof(intent));
}

public sealed record IconButton(
    [Showcase("""{"kind":"iconButton","key":"refresh","icon":"refresh-cw","tooltip":"Refresh","command":{"target":".","signal":"Refreshed"},"automationName":"Refresh"}""")]
    [Showcase("""{"kind":"iconButton","key":"copy-id","icon":"copy","tooltip":"Copy id","intent":{"intentKind":"Copy","arg":"neuron://owner/notes"},"automationName":"Copy id","enabled":false}""")]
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

public sealed record Intent([property: JsonPropertyName("intentKind")] IntentKind Kind, string? Arg = null) : Node;

public sealed record Toggle(string Key, string Label, bool IsOn, Command OnToggle, bool IsEnabled = true) : Node;

public sealed record CheckBox(string Key, string Label, bool IsOn, Command OnToggle, bool IsEnabled = true) : Node;

public sealed record Slider(string Key, string Label, double Value, double Min, double Max, Command OnChange, double Step = 1, bool IsEnabled = true) : Node;

public sealed record Select(string Key, string Label, string? SelectedId, IReadOnlyList<ComboBoxOption> Options, Command OnSelect, bool IsEnabled = true) : Node;

public sealed record Tabs(string Key, string? SelectedId, IReadOnlyList<TabStripItem> Items, Command OnSelect) : Node;

public sealed record Resolve(string PlanId);
