using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public readonly record struct ButtonBuilder
{
    private string? ExplicitKey { get; init; }
    private string LabelText { get; init; }
    private ButtonMixPreset Preset { get; init; }
    private string Tone { get; init; }
    private UiStyle? ExplicitStyle { get; init; }
    private Func<UiStyleBuilder, UiStyleBuilder>? StyleRefinement { get; init; }
    private string? IconSlug { get; init; }
    private bool IsSmall { get; init; }
    private ButtonVariant? ExplicitVariant { get; init; }
    private ControlSize? ExplicitSize { get; init; }
    private bool IsLoading { get; init; }
    private Node? LeadingNode { get; init; }
    private Node? TrailingNode { get; init; }
    private bool IsDisabled { get; init; }
    private string? GuardReason { get; init; }
    private string? TooltipText { get; init; }
    private Command? BoundCommand { get; init; }
    private string? AccessibleName { get; init; }
    private Intent? BoundIntent { get; init; }

    internal ButtonBuilder(string label, ButtonMixPreset preset, string tone, string? icon = null, bool small = false)
    {
        LabelText = label ?? string.Empty;
        Preset = preset;
        Tone = tone;
        IconSlug = icon;
        IsSmall = small;
    }

    public string? GuardMessage => GuardReason;

    public ButtonBuilder Key(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return this with { ExplicitKey = key };
    }

    public ButtonBuilder Icon(string? icon) => this with { IconSlug = icon };

    public ButtonBuilder Small(bool small = true)
        => this with { IsSmall = small, ExplicitSize = small && ExplicitSize is null ? ControlSize.Sm : ExplicitSize };

    public ButtonBuilder Variant(ButtonVariant variant) => this with { ExplicitVariant = variant };

    public ButtonBuilder Size(ControlSize size)
        => this with { ExplicitSize = size, IsSmall = size == ControlSize.Sm };

    public ButtonBuilder Loading(bool loading = true) => this with { IsLoading = loading };

    public ButtonBuilder Leading(Node? leading) => this with { LeadingNode = leading };

    public ButtonBuilder Trailing(Node? trailing) => this with { TrailingNode = trailing };

    public ButtonBuilder Shortcut(string keys)
        => this with { TrailingNode = string.IsNullOrWhiteSpace(keys) ? null : new KeyCap(keys.Trim(), Flat: true) };

    public ButtonBuilder Style(UiStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return this with { ExplicitStyle = style, StyleRefinement = null };
    }

    public ButtonBuilder Style(UiStyleBuilder style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return this with { ExplicitStyle = style.Build(), StyleRefinement = null };
    }

    public ButtonBuilder Style(Func<UiStyleBuilder, UiStyleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var previous = StyleRefinement;
        return this with
        {
            ExplicitStyle = null,
            StyleRefinement = previous is null ? configure : builder => configure(previous(builder)),
        };
    }

    public ButtonBuilder Disabled(bool disabled = true)
        => disabled ? this with { IsDisabled = true } : this;

    public ButtonBuilder Guard(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Broken ? this with { IsDisabled = true, GuardReason = rule.Message } : this;
    }

    public ButtonBuilder Tooltip(string? tooltip) => this with { TooltipText = tooltip };

    public ButtonBuilder Sends<TSignal>(TSignal signal) where TSignal : Signal
        => Sends(ScreenCommands.Sends(signal));

    public ButtonBuilder Sends(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return this with { BoundCommand = command, BoundIntent = null };
    }

    public ButtonBuilder AutomationName(string automationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationName);
        return this with { AccessibleName = automationName };
    }

    public ButtonBuilder WithIntent(IntentKind kind, string? arg = null)
        => this with { BoundIntent = new Intent(kind, arg), BoundCommand = null };

    public Button ToButton()
    {
        var label = LabelText ?? string.Empty;
        var key = ExplicitKey ?? SlugifyKey("btn", label.Length > 0 ? label : (IconSlug ?? "action"));
        var command = BoundCommand;
        if (command is null && BoundIntent is null) { command = CommandMetadata.Inert(); }
        if (command is not null && GuardReason is not null) { command = CommandMetadata.WithHint(command, GuardReason, tooltip: null); }
        return new Button(key, label, command, BoundIntent, !IsDisabled, Tone ?? ButtonTone.Neutral, AccessibleName ?? "", TooltipText)
        {
            Style = ResolveStyle(),
            Icon = IconSlug,
            Small = IsSmall,
            Variant = ResolveVariant(),
            Size = ExplicitSize,
            Loading = IsLoading,
            Leading = LeadingNode,
            Trailing = TrailingNode,
        };
    }

    public Node ToNode() => ToButton();

    public static implicit operator Button(ButtonBuilder builder)
    {
        return builder.ToButton();
    }

    private ButtonVariant ResolveVariant() => ExplicitVariant ?? Preset switch
    {
        ButtonMixPreset.Primary => ButtonVariant.Primary,
        ButtonMixPreset.Soft => ButtonVariant.Soft,
        ButtonMixPreset.Ghost => ButtonVariant.Ghost,
        ButtonMixPreset.DangerPrimary => ButtonVariant.DangerPrimary,
        ButtonMixPreset.Danger => ButtonVariant.DangerSecondary,
        ButtonMixPreset.Link => ButtonVariant.Link,
        _ => ButtonVariant.Secondary,
    };

    private UiStyle ResolveStyle()
        => ExplicitStyle ?? (StyleRefinement is not null
            ? StyleRefinement(OsMixStyles.ForButtonPreset(Preset, IsSmall)).Build()
            : OsMixStyles.ForButtonPreset(Preset, IsSmall).Build());

    internal static string SlugifyKey(string prefix, string text)
    {
        Span<char> chars = stackalloc char[Math.Min(48, text.Length)];
        var len = 0;
        var prevDash = false;
        for (var i = 0; i < text.Length && len < chars.Length; i++)
        {
            var ch = text[i];
            if (char.IsLetterOrDigit(ch)) { chars[len++] = char.ToLowerInvariant(ch); prevDash = false; }
            else if (!prevDash && len > 0) { chars[len++] = '-'; prevDash = true; }
        }
        while (len > 0 && chars[len - 1] == '-') { len--; }
        return len == 0 ? prefix : $"{prefix}:{new string(chars[..len])}";
    }
}
