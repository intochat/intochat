using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public readonly record struct IconButtonBuilder
{
    private string IconSlug { get; init; }
    private string TooltipText { get; init; }
    private ButtonBuilder Inner { get; init; }
    private UiStyle? ExplicitStyle { get; init; }
    private Func<UiStyleBuilder, UiStyleBuilder>? StyleRefinement { get; init; }

    internal IconButtonBuilder(string icon, string tooltip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(icon);
        ArgumentException.ThrowIfNullOrWhiteSpace(tooltip);
        IconSlug = icon;
        TooltipText = tooltip;
        Inner = new ButtonBuilder(tooltip, ButtonMixPreset.Ghost, ButtonTone.Neutral, icon, small: true);
    }

    public IconButtonBuilder Key(string key) => this with { Inner = Inner.Key(key) };

    public IconButtonBuilder AutomationName(string automationName)
        => this with { Inner = Inner.AutomationName(automationName) };

    public IconButtonBuilder Disabled(bool disabled = true)
        => this with { Inner = Inner.Disabled(disabled) };

    public IconButtonBuilder Guard(Rule rule) => this with { Inner = Inner.Guard(rule) };

    public IconButtonBuilder Style(UiStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return this with { ExplicitStyle = style, StyleRefinement = null };
    }

    public IconButtonBuilder Style(UiStyleBuilder style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return this with { ExplicitStyle = style.Build(), StyleRefinement = null };
    }

    public IconButtonBuilder Style(Func<UiStyleBuilder, UiStyleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var previous = StyleRefinement;
        return this with
        {
            ExplicitStyle = null,
            StyleRefinement = previous is null ? configure : builder => configure(previous(builder)),
        };
    }

    public IconButtonBuilder Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Inner = Inner.Sends(signal) };

    public IconButtonBuilder Sends(Command command) => this with { Inner = Inner.Sends(command) };

    public IconButtonBuilder WithIntent(IntentKind kind, string? arg = null)
        => this with { Inner = Inner.WithIntent(kind, arg) };

    public IconButton ToIconButton()
    {
        var button = Inner.ToButton();
        var style = ExplicitStyle ?? (StyleRefinement is not null
            ? StyleRefinement(OsMixStyles.IconButton()).Build()
            : OsMixStyles.IconButton().Build());
        return new IconButton(button.Key, IconSlug ?? string.Empty, TooltipText ?? string.Empty, button.Command, button.Intent, button.Enabled, button.AutomationName)
        {
            Style = style,
        };
    }

    public Node ToNode() => ToIconButton();

    public static implicit operator Node(IconButtonBuilder builder)
    {
        return builder.ToIconButton();
    }
}
