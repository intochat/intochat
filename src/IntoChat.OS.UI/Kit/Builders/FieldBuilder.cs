using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public readonly record struct FieldBuilder
{
    private string? ExplicitKey { get; init; }
    private string NameText { get; init; }
    private bool HasExplicitLabel { get; init; }
    private string? ExplicitLabel { get; init; }
    private string? ControlledValue { get; init; }
    private string? HelperText { get; init; }
    private string? ErrorText { get; init; }
    private bool LiveChange { get; init; }
    private string? InlineSaveState { get; init; }
    private string? InlineSaveLabel { get; init; }
    private FieldKind Kind { get; init; }
    private string? PlaceholderText { get; init; }
    private Command? OnSubmitCommand { get; init; }
    private string? AccessibleName { get; init; }

    internal FieldBuilder(string name, FieldKind kind, string? placeholder = null)
    {
        NameText = name ?? string.Empty;
        Kind = kind;
        PlaceholderText = placeholder;
    }

    public FieldBuilder Key(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return this with { ExplicitKey = key };
    }

    public FieldBuilder Label(string label)
        => this with { HasExplicitLabel = true, ExplicitLabel = label ?? string.Empty };

    public FieldBuilder NoLabel() => Label(string.Empty);

    public FieldBuilder Value(string? value) => this with { ControlledValue = value ?? string.Empty };

    public FieldBuilder Description(string? description) => this with { HelperText = description };

    public FieldBuilder Error(string? error) => this with { ErrorText = error };

    public FieldBuilder Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { ErrorText = rule.Message } : this;
    }

    public FieldBuilder Placeholder(string? placeholder) => this with { PlaceholderText = placeholder };

    public FieldBuilder AutomationName(string automationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationName);
        return this with { AccessibleName = automationName };
    }

    public FieldBuilder Sends<TSignal>(TSignal signal) where TSignal : Signal
        => Sends(ScreenCommands.Sends(signal));

    public FieldBuilder Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { OnSubmitCommand = command };
    }

    public FieldBuilder SendsOnChange<TSignal>(TSignal signal) where TSignal : Signal
        => SendsOnChange(ScreenCommands.Sends(signal));

    public FieldBuilder SendsOnChange(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { LiveChange = true, OnSubmitCommand = command };
    }

    public FieldBuilder InlineSave(string state = "dirty", string saveLabel = "Save")
        => this with
        {
            InlineSaveState = string.IsNullOrWhiteSpace(state) ? "idle" : state.Trim(),
            InlineSaveLabel = string.IsNullOrWhiteSpace(saveLabel) ? "Save" : saveLabel.Trim(),
        };

    public Node ToNode()
    {
        var name = NameText ?? string.Empty;
        var key = ExplicitKey ?? ButtonBuilder.SlugifyKey("field", name);
        var command = CommandMetadata.WithField(
            OnSubmitCommand,
            HasExplicitLabel,
            ExplicitLabel,
            ControlledValue,
            HelperText,
            ErrorText,
            LiveChange,
            InlineSaveState,
            InlineSaveLabel);
        var auto = ResolveFieldAutomationName(AccessibleName, HasExplicitLabel, ExplicitLabel, name, PlaceholderText, key);
        return new Field(key, name, Kind, PlaceholderText, command, auto);
    }

    public static implicit operator Node(FieldBuilder builder)
    {
        return builder.ToNode();
    }

    internal static string ResolveFieldAutomationName(
        string? explicitAutomation,
        bool hasExplicitLabel,
        string? explicitLabel,
        string? name,
        string? placeholder,
        string key)
    {
        if (!string.IsNullOrWhiteSpace(explicitAutomation)) { return explicitAutomation; }
        if (hasExplicitLabel)
        {
            if (!string.IsNullOrWhiteSpace(explicitLabel)) { return explicitLabel; }
            if (!string.IsNullOrWhiteSpace(placeholder)) { return placeholder; }
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }
        return FirstNonBlank(placeholder, name) ?? key;
    }

    private static string? FirstNonBlank(string? first, string? second)
        => !string.IsNullOrWhiteSpace(first) ? first : (!string.IsNullOrWhiteSpace(second) ? second : null);
}
