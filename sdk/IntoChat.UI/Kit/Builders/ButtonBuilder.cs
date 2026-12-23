using IntoChat.Rules;

namespace IntoChat.UI;

public readonly record struct ButtonBuilder
{
    private string? ExplicitKey { get; init; }
    private string LabelText { get; init; }
    private ButtonVariant BaseVariant { get; init; }
    private string Tone { get; init; }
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

    internal ButtonBuilder(string label, ButtonVariant variant, string tone, string? icon = null, bool small = false)
    {
        LabelText = label ?? string.Empty;
        BaseVariant = variant;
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
        var variant = ExplicitVariant ?? BaseVariant;
        return new Button(key, label, BoundCommand, BoundIntent, !IsDisabled, Tone ?? ButtonTone.Neutral, AccessibleName ?? "", TooltipText)
        {
            Icon = IconSlug,
            Small = IsSmall,
            Variant = variant,
            Size = ExplicitSize,
            Loading = IsLoading,
            Leading = LeadingNode,
            Trailing = TrailingNode,
            GuardReason = GuardReason,
        };
    }

    public Node ToNode() => ToButton();

    public static implicit operator Button(ButtonBuilder builder)
    {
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
            if (char.IsLetterOrDigit(ch)) { chars[len++] = char.ToLowerInvariant(ch); prevDash = false; }
            else if (!prevDash && len > 0) { chars[len++] = '-'; prevDash = true; }
        }
        while (len > 0 && chars[len - 1] == '-') { len--; }
        return len == 0 ? prefix : $"{prefix}:{new string(chars[..len])}";
    }
}
