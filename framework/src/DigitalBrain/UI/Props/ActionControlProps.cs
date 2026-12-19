using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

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

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnClick is { } click && signal == ClickSignal ? click with { Target = "." } : null;
}

public sealed record CheckBoxProps(
    string Label,
    bool IsEnabled = true,
    string? AutomationName = null,
    bool? IsOn = null,
    Command? OnChange = null) : ControlProps(IsEnabled, AutomationName), ICommandRedirect
{
    private const string SetCheckedSignal = "control.setChecked";

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}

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

    public Command? RedirectOf(string signal, JsonElement? args)
        => OnChange is { } change && signal == SetCheckedSignal && args is { ValueKind: JsonValueKind.Object } json
            && json.TryGetProperty("isOn", out var isOn) && isOn.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? CommandRedirects.With(change, "isOn", isOn)
                : null;
}


public sealed record ExpanderProps(string Header, IReadOnlyList<Node> Children, bool IsEnabled = true, string? AutomationName = null)
    : ControlProps(IsEnabled, AutomationName);

