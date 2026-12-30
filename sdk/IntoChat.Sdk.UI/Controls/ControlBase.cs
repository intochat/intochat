using System.ComponentModel;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Sdk.UI.Controls;

public interface IUIControl
{
    string Key { get; }
    bool Enabled { get; }
    bool Visible { get; }
    string? Tooltip { get; }
    string AutomationName { get; }
    ControlSize? Size { get; }
    string? GuardReason { get; }
    Command? OnHover { get; }
    int? TabIndex { get; }
    bool AutoFocus { get; }
}

public abstract record UIControl(string Key) : Node, IUIControl
{
    [DefaultValue(true)]
    public bool Enabled { get; init; } = true;

    [DefaultValue(true)]
    public bool Visible { get; init; } = true;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tooltip { get; init; }

    public string AutomationName { get; init; } = Key;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ControlSize? Size { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GuardReason { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? OnHover { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TabIndex { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoFocus { get; init; }
}

public abstract record ActionControl(string Key) : UIControl(Key);

public abstract record InputControl(string Key) : UIControl(Key)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Helper { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LiveChange { get; init; }
}

public static class UIControlExtensions
{
    public static T Guard<T>(this T control, Rule rule) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(rule);
        if (!rule.Broken)
        {
            return control;
        }

        if (control is InputControl input)
        {
            return (T)(UIControl)(input with { Error = rule.Message });
        }

        return control with { Enabled = false, GuardReason = rule.Message };
    }

    public static T WithTooltip<T>(this T control, string tooltip) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { Tooltip = tooltip };
    }

    public static T WithSize<T>(this T control, ControlSize size) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { Size = size };
    }

    public static T DisabledWhen<T>(this T control, bool condition, string? reason = null) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return condition ? control with { Enabled = false, GuardReason = reason } : control;
    }

    public static T VisibleWhen<T>(this T control, bool condition) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { Visible = condition };
    }

    public static T WithHover<T, TSignal>(this T control, TSignal signal)
        where T : UIControl
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { OnHover = ScreenCommands.Sends(signal) };
    }

    public static T WithTabIndex<T>(this T control, int tabIndex) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { TabIndex = tabIndex };
    }

    public static T SkipTabStop<T>(this T control) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { TabIndex = -1 };
    }

    public static T WithAutoFocus<T>(this T control, bool autoFocus = true) where T : UIControl
    {
        ArgumentNullException.ThrowIfNull(control);
        return control with { AutoFocus = autoFocus };
    }
}

internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }

    public static bool Equal<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}
