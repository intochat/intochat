using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>Fluent icon-only button builder: the same bindings as <see cref="ButtonBuilder"/>, built as an <see cref="DigitalBrain.UI.IconButton"/>.</summary>

public sealed class FieldBuilder : KitNode
{
    private string? _explicitKey;
    private readonly string _name;
    private bool _hasExplicitLabel;
    private string? _explicitLabel;
    private string? _controlledValue;
    private string? _helper;
    private string? _error;
    private bool _liveChange;
    private string? _inlineSaveState;
    private string? _inlineSaveLabel;
    private readonly FieldKind _kind;
    private string? _placeholder;
    private Command? _onSubmit;
    private string? _automationName;

    internal FieldBuilder(string name, FieldKind kind, string? placeholder = null)
    {
        _name = name ?? string.Empty;
        _kind = kind;
        _placeholder = placeholder;
    }

    public FieldBuilder Key(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _explicitKey = key;
        return this;
    }

    /// <summary>Sets the visible human label above the field (pass <c>""</c> to hide the label row on compact/toolbar inputs).</summary>
    public FieldBuilder Label(string label)
    {
        _hasExplicitLabel = true;
        _explicitLabel = label ?? string.Empty;
        return this;
    }

    /// <summary>Hides the top label row for compact toolbar / inline inputs.</summary>
    public FieldBuilder NoLabel() => Label(string.Empty);

    /// <summary>The text the screen's state holds for this field; the field shows it while the person is not typing in it.</summary>
    public FieldBuilder Value(string? value)
    {
        _controlledValue = value ?? string.Empty;
        return this;
    }

    /// <summary>Sets optional helper description text beneath the field.</summary>
    public FieldBuilder Description(string? description)
    {
        _helper = description;
        return this;
    }

    /// <summary>Sets an inline validation error message beneath the field.</summary>
    public FieldBuilder Error(string? error)
    {
        _error = error;
        return this;
    }

    /// <summary>Displays <see cref="Rule.Message"/> as an inline field validation error whenever <see cref="Rule.Broken"/> is true.</summary>
    public FieldBuilder Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Broken)
        {
            _error = rule.Message;
        }

        return this;
    }

    public FieldBuilder Placeholder(string? placeholder)
    {
        _placeholder = placeholder;
        return this;
    }

    /// <summary>Sets the accessible name; defaults cleanly from label, name, or placeholder when omitted.</summary>
    public FieldBuilder AutomationName(string automationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationName);
        _automationName = automationName;
        return this;
    }

    /// <summary>Binds a typed signal a submission sends, with the typed text as <c>value</c>, to the view's own neuron (".").</summary>
    public FieldBuilder Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal => Sends(DigitalBrain.ScreenCommands.Sends(signal));

    /// <summary>Binds the <see cref="Command"/> a field submission sends, with the typed text as <c>value</c>.</summary>
    public FieldBuilder Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _onSubmit = command;
        return this;
    }

    /// <summary>Binds the <see cref="Command"/> the field sends, with the typed text as <c>value</c>, after each pause in typing
    /// and on submit: the way a screen keeps what a person types in its state.</summary>
    public FieldBuilder SendsOnChange<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal => SendsOnChange(DigitalBrain.ScreenCommands.Sends(signal));

    /// <summary>Binds the <see cref="Command"/> the field sends, with the typed text as <c>value</c>, after each pause in typing
    /// and on submit: the way a screen keeps what a person types in its state.</summary>
    public FieldBuilder SendsOnChange(Command command)
    {
        _liveChange = true;
        return Sends(command);
    }

    /// <summary>Renders the field as an inline single-field edit-and-save control (<c>FigCraft</c> <c>Control/InlineSave</c>, <c>DESIGN.md</c> §11.4).</summary>
    /// <param name="state"><c>idle</c>, <c>dirty</c>, <c>saving</c>, <c>saved</c>, or <c>invalid</c>.</param>
    /// <param name="saveLabel">Action pill label when idle/dirty (default <c>"Save"</c>).</param>
    public FieldBuilder InlineSave(string state = "dirty", string saveLabel = "Save")
    {
        _inlineSaveState = string.IsNullOrWhiteSpace(state) ? "idle" : state.Trim();
        _inlineSaveLabel = string.IsNullOrWhiteSpace(saveLabel) ? "Save" : saveLabel.Trim();
        return this;
    }

    public override Node ToNode()
    {
        var key = _explicitKey ?? ButtonBuilder.SlugifyKey("field", _name);
        var command = CommandMetadata.WithField(
            _onSubmit,
            _hasExplicitLabel,
            _explicitLabel,
            _controlledValue,
            _helper,
            _error,
            _liveChange,
            _inlineSaveState,
            _inlineSaveLabel);
        var auto = ResolveFieldAutomationName(_automationName, _hasExplicitLabel, _explicitLabel, _name, _placeholder, key);
        return new Field(key, _name, _kind, _placeholder, command, auto);
    }

    internal static string ResolveFieldAutomationName(
        string? explicitAutomation,
        bool hasExplicitLabel,
        string? explicitLabel,
        string? name,
        string? placeholder,
        string key)
    {
        if (!string.IsNullOrWhiteSpace(explicitAutomation))
        {
            return explicitAutomation;
        }

        if (hasExplicitLabel)
        {
            if (!string.IsNullOrWhiteSpace(explicitLabel))
            {
                return explicitLabel;
            }

            if (!string.IsNullOrWhiteSpace(placeholder))
            {
                return placeholder;
            }
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (!string.IsNullOrWhiteSpace(placeholder))
        {
            return placeholder;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return key;
    }
}
