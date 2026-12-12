using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>Fluent icon-only button builder: the same bindings as <see cref="ButtonBuilder"/>, built as an <see cref="DigitalBrain.UI.IconButton"/>.</summary>

public sealed class IconButtonBuilder
{
    private readonly string _icon;
    private readonly string _tooltip;
    private readonly ButtonBuilder _button;
    private UiStyle? _explicitStyle;
    private Func<UiStyleBuilder, UiStyleBuilder>? _styleRefinement;

    internal IconButtonBuilder(string icon, string tooltip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(icon);
        ArgumentException.ThrowIfNullOrWhiteSpace(tooltip);
        _icon = icon;
        _tooltip = tooltip;
        _button = new ButtonBuilder(tooltip, ButtonMixPreset.Ghost, tone: ButtonTone.Neutral, icon: icon, small: true);
    }

    /// <summary>Overrides the deterministic node key.</summary>
    public IconButtonBuilder Key(string key) { _button.Key(key); return this; }

    /// <summary>Sets the accessible name; the key is used when none is set.</summary>
    public IconButtonBuilder AutomationName(string automationName) { _button.AutomationName(automationName); return this; }

    /// <summary>Explicitly disables (or enables) the button.</summary>
    public IconButtonBuilder Disabled(bool disabled = true) { _button.Disabled(disabled); return this; }

    /// <summary>Disables the button while <paramref name="rule"/> is broken (see <see cref="ButtonBuilder.Guard(Rule)"/>).</summary>
    public IconButtonBuilder Guard(Rule rule) { _button.Guard(rule); return this; }

    /// <summary>Applies an explicit <see cref="Mix.Style()"/> token block to this icon button.</summary>
    public IconButtonBuilder Style(UiStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        _explicitStyle = style;
        _styleRefinement = null;
        return this;
    }

    /// <summary>Applies an explicit <see cref="UiStyleBuilder"/> to this icon button.</summary>
    public IconButtonBuilder Style(UiStyleBuilder style)
    {
        ArgumentNullException.ThrowIfNull(style);
        _explicitStyle = style.Build();
        _styleRefinement = null;
        return this;
    }

    /// <summary>Refines this icon button's default <see cref="Mix.Style()"/> preset fluently.</summary>
    public IconButtonBuilder Style(Func<UiStyleBuilder, UiStyleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _explicitStyle = null;
        var previous = _styleRefinement;
        _styleRefinement = previous is null ? configure : builder => configure(previous(builder));
        return this;
    }

    /// <summary>Binds a typed signal a click sends to the <c>[On]</c> reaction of the view's own neuron (".").</summary>
    public IconButtonBuilder Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal { _button.Sends(signal); return this; }

    /// <summary>Binds the <see cref="Command"/> a click sends.</summary>
    public IconButtonBuilder Sends(Command command) { _button.Sends(command); return this; }

    /// <summary>Binds a client-local <see cref="DigitalBrain.UI.Intent"/>.</summary>
    public IconButtonBuilder WithIntent(IntentKind kind, string? arg = null) { _button.WithIntent(kind, arg); return this; }

    /// <summary>Materializes this builder as an <see cref="DigitalBrain.UI.IconButton"/>.</summary>
    public IconButton ToIconButton()
    {
        var button = _button.ToButton();
        var style = _explicitStyle ?? (_styleRefinement is not null
            ? _styleRefinement(OsMixStyles.IconButton()).Build()
            : OsMixStyles.IconButton().Build());
        return new IconButton(button.Key, _icon, _tooltip, button.Command, button.Intent, button.Enabled, button.AutomationName)
        {
            Style = style,
        };
    }

    /// <summary>Materializes this builder as a <see cref="Node"/>.</summary>
    public Node ToNode() => ToIconButton();

    public static implicit operator Node(IconButtonBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ToIconButton();
    }
}

/// <summary>
/// Fluent interactive button builder: a typed signal a press sends (<c>.Sends(new TasksAdvance())</c>), domain rule guards (<c>.Guard(rule)</c>), client-local intents, and typed <see cref="Mix.Style()"/> visual styles.
/// </summary>
