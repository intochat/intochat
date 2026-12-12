using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>The props of a button control: what its parent decides.</summary>
/// <param name="Label">The text drawn on the button.</param>
/// <param name="Tone">The visual emphasis (e.g. primary, secondary, ghost, danger); null uses default.</param>
/// <param name="Icon">An optional icon name.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="Compact">True renders compact desktop toolbar density (`30px`).</param>
/// <param name="Tooltip">Optional hover hint or guard explanation.</param>
/// <param name="OnClick">The parent's own command a click is: the parent's Send runs it on the parent (".") in the same call, and the child is not reached.</param>
public sealed record ButtonProps(
    string Label,
    string? Tone = null,
    string? Icon = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool Compact = false,
    string? Tooltip = null,
    Command? OnClick = null,
    ButtonVariant? Variant = null,
    ControlSize? Size = null,
    bool IsLoading = false,
    string? Shortcut = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string ClickSignal = "control.click";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnClick is { } click && signal == ClickSignal ? click with { Target = "." } : null;
}

/// <summary>The props of a check box: what its parent decides.</summary>
/// <param name="Label">The text beside the box.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="IsOn">Set when the parent owns the value (a controlled control): drawn instead of the child's state, and a command
/// signals Toggled with the value it asks for, every time; the child stores nothing. Null leaves the value to the child.</param>
/// <param name="OnChange">The parent's own command a change is: runs on the parent (".") in the same call with <c>isOn</c> added.</param>
public sealed record CheckBoxProps(
    string Label,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool? IsOn = null,
    Command? OnChange = null) : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SetCheckedSignal = "control.setChecked";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}

/// <summary>The props of a toggle switch: what its parent decides.</summary>
/// <param name="Label">The header beside the switch.</param>
/// <param name="OnContent">The text shown while on; null shows none.</param>
/// <param name="OffContent">The text shown while off; null shows none.</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label.</param>
/// <param name="IsOn">Set when the parent owns the value (a controlled control): drawn instead of the child's state, and a command
/// signals Toggled with the value it asks for, every time; the child stores nothing. Null leaves the value to the child.</param>
/// <param name="OnChange">The parent's own command a change is, the way a button carries its command: the parent's Send runs it on
/// the parent (".") in the same call, with the value asked for added as <c>isOn</c>, and the child is not reached. Null routes the
/// change to the child, which signals Toggled (a parent that follows it reacts, which is never the person in person).</param>
public sealed record ToggleSwitchProps(
    string Label,
    string? OnContent = null,
    string? OffContent = null,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool? IsOn = null,
    Command? OnChange = null,
    bool Locked = false,
    string? LockedReason = null)
    : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SetCheckedSignal = "control.setChecked";

    /// <inheritdoc />
    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}


/// <summary>The props of an expander: what its parent decides.</summary>
/// <param name="Header">The always-visible header.</param>
/// <param name="Children">The content shown while expanded (data nodes).</param>
/// <param name="IsEnabled">False draws it disabled; its parent refuses commands to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the header.</param>
public sealed record ExpanderProps(string Header, IReadOnlyList<Node> Children, bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName);

