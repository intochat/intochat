
namespace IntoChat.UI;

public static partial class Kit
{
    public static TextBuilder Text(string value) => new(value);

    public static TextBuilder MutedText(string value) => new(value, "muted");

    public static Markdown Markdown(string value) => new(value ?? string.Empty);

    public static Heading Heading(string value, int level = 2, string? subtitle = null)
        => new(value, level, subtitle);

    public static TagPill StatusPill(StatusKind status, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var (tone, icon) = StatusLook(status);
        return new TagPill(label, tone, icon);
    }

    private static (string Tone, string? Icon) StatusLook(StatusKind status) => status switch
    {
        StatusKind.Done => ("done", Icons.Check),
        StatusKind.Working => ("working", Icons.LoaderCircle),
        StatusKind.Error => ("error", Icons.TriangleAlert),
        StatusKind.NeedsYou => ("accent", Icons.Hand),
        _ => ("neutral", null),
    };

    public static TagPill StatusChip(StatusKind status, string label)
        => StatusPill(status, label);

    public static KeyCap KeyCap(string keys, bool flat = false)
        => new(keys ?? string.Empty, flat);

    public static StatCardNode Metric(
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string? key = null,
        string automationName = "")
        => new(key ?? ButtonBuilder.SlugifyKey("metric", label), label, value, delta, tone, icon, automationName);

    public static StatCardNode StatCard(
        string key,
        string label,
        string value,
        string? delta = null,
        BadgeTone tone = BadgeTone.Neutral,
        string? icon = null,
        string automationName = "")
        => new(key, label, value, delta, tone, icon, automationName);

    public static Badge StatusWord(StatusKind kind, string label)
        => new(label, StatusLook(kind).Tone) { Word = true };

    public static Command Sends<TSignal>(TSignal signal) where TSignal : DigitalBrain.Signal
        => IntoChat.UI.ScreenCommands.Sends(signal);

    public static EmptyStateNode Empty(string title, string? body = null, params Button[] suggestions)
        => new(title, body, suggestions.Length == 0 ? null : suggestions);

    public static InfoBar Banner(string title, string message, string tone = "neutral", Button? action = null, Command? close = null, string key = "")
        => new(title, message, tone, action, close, key);

    public static ErrorBoundaryNode ErrorBoundaryCard(
        string title,
        string message,
        string? detail = null,
        string retryLabel = "Retry",
        Command? retryCommand = null,
        string retryKey = "retry",
        string automationName = "")
    {
        var label = string.IsNullOrWhiteSpace(retryLabel) ? "Retry" : retryLabel;
        var retry = retryCommand is null
            ? null
            : new Button(string.IsNullOrWhiteSpace(retryKey) ? "retry" : retryKey, label, retryCommand, AutomationName: label);
        return new ErrorBoundaryNode(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);
    }

    public static ErrorBoundaryNode ErrorBoundaryCard(
        string title,
        string message,
        string? detail,
        Button? retry,
        string automationName = "")
        => new(title ?? string.Empty, message ?? string.Empty, detail, retry, automationName);
}
