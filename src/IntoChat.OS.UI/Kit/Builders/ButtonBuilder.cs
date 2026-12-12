using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>Fluent icon-only button builder: the same bindings as <see cref="ButtonBuilder"/>, built as an <see cref="DigitalBrain.UI.IconButton"/>.</summary>

public sealed class ButtonBuilder
{
    private string? _explicitKey;
    private readonly string _label;
    private readonly ButtonMixPreset _preset;
    private readonly string _tone;
    private UiStyle? _explicitStyle;
    private Func<UiStyleBuilder, UiStyleBuilder>? _styleRefinement;
    private string? _icon;
    private bool _small;
    private ButtonVariant? _variant;
    private ControlSize? _size;
    private bool _loading;
    private Node? _leading;
    private Node? _trailing;
    private bool _enabled = true;
    private string? _guardMessage;
    private string? _tooltip;
    private Command? _command;
    private string? _automationName;
    private Intent? _intent;

    internal ButtonBuilder(string label, ButtonMixPreset preset, string tone, string? icon = null, bool small = false)
    {
        _label = label ?? string.Empty;
        _preset = preset;
        _tone = tone;
        _icon = icon;
        _small = small;
    }

    /// <summary>Broken domain rule message when guarded by <see cref="Guard(Rule)"/> and the rule is currently broken; otherwise <c>null</c>.</summary>
    public string? GuardMessage => _guardMessage;

    /// <summary>Overrides the deterministic node key.</summary>
    public ButtonBuilder Key(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _explicitKey = key;
        return this;
    }

    /// <summary>Sets the Lucide icon slug shown inside the button.</summary>
    public ButtonBuilder Icon(string? icon)
    {
        _icon = icon;
        return this;
    }

    /// <summary>Renders the compact 30px desktop button height.</summary>
    public ButtonBuilder Small(bool small = true)
    {
        _small = small;
        if (small && _size is null)
        {
            _size = ControlSize.Sm;
        }
        return this;
    }

    /// <summary>Sets the semantic <see cref="ButtonVariant"/> (<c>Primary</c>, <c>Secondary</c>, <c>Soft</c>, <c>Ghost</c>, <c>DangerPrimary</c>, <c>DangerSecondary</c>, <c>Link</c>).</summary>
    public ButtonBuilder Variant(ButtonVariant variant)
    {
        _variant = variant;
        return this;
    }

    /// <summary>Sets the semantic <see cref="ControlSize"/> (<c>Sm</c>, <c>Md</c>, <c>Lg</c>).</summary>
    public ButtonBuilder Size(ControlSize size)
    {
        _size = size;
        _small = size == ControlSize.Sm;
        return this;
    }

    /// <summary>Renders an inline working spinner and disables duplicate activation while <paramref name="loading"/> is true.</summary>
    public ButtonBuilder Loading(bool loading = true)
    {
        _loading = loading;
        return this;
    }

    /// <summary>Slots a leading <see cref="Node"/> (e.g. a status badge or icon node) before the label.</summary>
    public ButtonBuilder Leading(Node? leading)
    {
        _leading = leading;
        return this;
    }

    /// <summary>Slots a trailing <see cref="Node"/> (e.g. <see cref="KeyCap"/> or count pill) after the label.</summary>
    public ButtonBuilder Trailing(Node? trailing)
    {
        _trailing = trailing;
        return this;
    }

    /// <summary>Slots a flat keyboard shortcut <see cref="KeyCap"/> inside the trailing slot (<c>DESIGN.md</c> §11.10).</summary>
    public ButtonBuilder Shortcut(string keys)
    {
        _trailing = string.IsNullOrWhiteSpace(keys) ? null : new KeyCap(keys.Trim(), Flat: true);
        return this;
    }

    /// <summary>Applies an explicit <see cref="Mix.Style()"/> token block to this button.</summary>
    public ButtonBuilder Style(UiStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        _explicitStyle = style;
        _styleRefinement = null;
        return this;
    }

    /// <summary>Applies an explicit <see cref="UiStyleBuilder"/> to this button.</summary>
    public ButtonBuilder Style(UiStyleBuilder style)
    {
        ArgumentNullException.ThrowIfNull(style);
        _explicitStyle = style.Build();
        _styleRefinement = null;
        return this;
    }

    /// <summary>Refines this button's default <see cref="Mix.Style()"/> preset fluently.</summary>
    public ButtonBuilder Style(Func<UiStyleBuilder, UiStyleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _explicitStyle = null;
        var previous = _styleRefinement;
        _styleRefinement = previous is null ? configure : builder => configure(previous(builder));
        return this;
    }

    /// <summary>Explicitly disables (or enables) the button.</summary>
    public ButtonBuilder Disabled(bool disabled = true)
    {
        if (disabled)
        {
            _enabled = false;
        }

        return this;
    }

    /// <summary>
    /// Binds a domain <see cref="Rule"/> directly to the button: disables the control when <see cref="Rule.Broken"/> is true
    /// and records <see cref="Rule.Message"/> on <see cref="GuardMessage"/> (and wire <c>guardReason</c> tooltip metadata).
    /// Direct API/MCP invocation still enforces the exact same rule.
    /// </summary>
    public ButtonBuilder Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Broken)
        {
            _enabled = false;
            _guardMessage = rule.Message;
        }

        return this;
    }

    /// <summary>Attaches a <c>DESIGN.md</c> §10.8 tooltip message rendered on hover/focus.</summary>
    public ButtonBuilder Tooltip(string? tooltip)
    {
        _tooltip = tooltip;
        return this;
    }

    /// <summary>Binds a typed signal a click sends to the <c>[On]</c> reaction of the view's own neuron (".").</summary>
    public ButtonBuilder Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal => Sends(DigitalBrain.ScreenCommands.Sends(signal));

    /// <summary>Binds the <see cref="Command"/> a click sends to a neuron address relative to the view's neuron.</summary>
    public ButtonBuilder Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _command = command;
        _intent = null;
        return this;
    }

    /// <summary>Sets the accessible name; the key is used when none is set.</summary>
    public ButtonBuilder AutomationName(string automationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationName);
        _automationName = automationName;
        return this;
    }

    /// <summary>Binds a client-local <see cref="DigitalBrain.UI.Intent"/> (copy, open window, open settings).</summary>
    public ButtonBuilder WithIntent(IntentKind kind, string? arg = null)
    {
        _intent = new Intent(kind, arg);
        _command = null;
        return this;
    }

    /// <summary>Materializes this builder directly as a typed <see cref="Button"/> record.</summary>
    public Button ToButton()
    {
        var key = _explicitKey ?? SlugifyKey("btn", _label.Length > 0 ? _label : (_icon ?? "action"));
        var command = _command;
        var intent = _intent;
        if (command is null && intent is null)
        {
            // DigitalBrain.UI.Button requires either Command or Intent; an unbound button sends the inert signal.
            command = CommandMetadata.Inert();
        }

        if (command is not null && _guardMessage is not null)
        {
            command = CommandMetadata.WithHint(command, _guardMessage, tooltip: null);
        }

        var resolvedVariant = _variant ?? _preset switch
        {
            ButtonMixPreset.Primary => ButtonVariant.Primary,
            ButtonMixPreset.Soft => ButtonVariant.Soft,
            ButtonMixPreset.Ghost => ButtonVariant.Ghost,
            ButtonMixPreset.DangerPrimary => ButtonVariant.DangerPrimary,
            ButtonMixPreset.Danger => ButtonVariant.DangerSecondary,
            ButtonMixPreset.Link => ButtonVariant.Link,
            _ => ButtonVariant.Secondary,
        };

        var style = _explicitStyle ?? (_styleRefinement is not null
            ? _styleRefinement(OsMixStyles.ForButtonPreset(_preset, _small)).Build()
            : OsMixStyles.ForButtonPreset(_preset, _small).Build());

        return new Button(key, _label, command, intent, _enabled, _tone, _automationName ?? "", _tooltip)
        {
            Style = style,
            Icon = _icon,
            Small = _small,
            Variant = resolvedVariant,
            Size = _size,
            Loading = _loading,
            Leading = _leading,
            Trailing = _trailing,
        };
    }

    /// <summary>Materializes this builder as a <see cref="Node"/>.</summary>
    public Node ToNode() => ToButton();

    public static implicit operator Button(ButtonBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToButton();
    }

    internal static string SlugifyKey(string prefix, string text)
    {
        Span<char> chars = stackalloc char[Math.Min(48, text.Length)];
        var len = 0;
        var prevDash = false;
        for (var i = 0; i < text.Length && len < chars.Length; i++)
        {
            var ch = text[i];
            if (char.IsLetterOrDigit(ch))
            {
                chars[len++] = char.ToLowerInvariant(ch);
                prevDash = false;
            }
            else if (!prevDash && len > 0)
            {
                chars[len++] = '-';
                prevDash = true;
            }
        }

        while (len > 0 && chars[len - 1] == '-')
        {
            len--;
        }

        return len == 0 ? prefix : $"{prefix}:{new string(chars[..len])}";
    }
}

/// <summary>
/// Fluent editable field builder: the typed signal a submit sends, or sends after each pause in typing, with the text as <c>value</c>.
/// </summary>
