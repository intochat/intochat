using IntoChat.Rules;

namespace IntoChat.UI;

public readonly record struct IconButtonBuilder
{
    private string IconSlug { get; init; }
    private string TooltipText { get; init; }
    private ButtonBuilder Inner { get; init; }

    internal IconButtonBuilder(string icon, string tooltip)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(icon);
        ArgumentException.ThrowIfNullOrWhiteSpace(tooltip);
        IconSlug = icon;
        TooltipText = tooltip;
        Inner = new ButtonBuilder(tooltip, ButtonVariant.Ghost, ButtonTone.Neutral, icon, small: true);
    }

    public IconButtonBuilder Key(string key) => this with { Inner = Inner.Key(key) };

    public IconButtonBuilder AutomationName(string automationName)
        => this with { Inner = Inner.AutomationName(automationName) };

    public IconButtonBuilder Disabled(bool disabled = true)
        => this with { Inner = Inner.Disabled(disabled) };

    public IconButtonBuilder Guard(Rule rule) => this with { Inner = Inner.Guard(rule) };

    public IconButtonBuilder Sends<TSignal>(TSignal signal) where TSignal : Signal
        => this with { Inner = Inner.Sends(signal) };

    public IconButtonBuilder Sends(Command command) => this with { Inner = Inner.Sends(command) };

    public IconButtonBuilder WithIntent(IntentKind kind, string? arg = null)
        => this with { Inner = Inner.WithIntent(kind, arg) };

    public IconButton ToIconButton()
    {
        var button = Inner.ToButton();
        return new IconButton(button.Key, IconSlug ?? string.Empty, TooltipText ?? string.Empty, button.Command, button.Intent, button.Enabled, button.AutomationName);
    }

    public Node ToNode() => ToIconButton();

    public static implicit operator Node(IconButtonBuilder builder)
    {
        return builder.ToIconButton();
    }
}
