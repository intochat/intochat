using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
namespace IntoChat.Sdk.UI.Kit;

public static class Kit
{
    public static Column VStack(double gap, params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = gap };

    public static Column VStack(params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = Space.Md };

    public static Row HStack(double gap, params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = gap };

    public static Row HStack(params ReadOnlySpan<Node?> children)
        => new(Compact(children)) { Gap = Space.Md };

    public static Grid Grid(int columns, double gap, params ReadOnlySpan<Node?> children)
        => new(Math.Max(1, columns), Compact(children), gap);

    public static Button Button(
        string label,
        Command command,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        string? key = null,
        bool small = false)
        => new(
            key ?? Slug("btn", label.Length > 0 ? label : (icon ?? "action")),
            label ?? string.Empty,
            Command: command,
            Tone: variant == ButtonVariant.Primary ? ButtonTone.Accent : ButtonTone.Neutral)
        {
            Variant = variant,
            Icon = icon,
            Small = small,
            Size = small ? ControlSize.Sm : null,
        };

    public static Button Button<TSignal>(
        string label,
        TSignal signal,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        string? key = null,
        bool small = false) where TSignal : Signal
        => Button(label, ScreenCommands.Sends(signal), variant, icon, key, small);

    public static Button Button(
        string label,
        Intent intent,
        ButtonVariant variant = ButtonVariant.Secondary,
        string? icon = null,
        string? key = null,
        bool small = false)
        => new(
            key ?? Slug("btn", label.Length > 0 ? label : (icon ?? "action")),
            label ?? string.Empty,
            Intent: intent,
            Tone: variant == ButtonVariant.Primary ? ButtonTone.Accent : ButtonTone.Neutral)
        {
            Variant = variant,
            Icon = icon,
            Small = small,
            Size = small ? ControlSize.Sm : null,
        };

    public static IconButton IconButton(string icon, string tooltip, Command command, string? key = null)
        => new(key ?? Slug("btn", tooltip), icon, tooltip, Command: command, AutomationName: tooltip);

    public static IconButton IconButton<TSignal>(string icon, string tooltip, TSignal signal, string? key = null)
        where TSignal : Signal
        => IconButton(icon, tooltip, ScreenCommands.Sends(signal), key);

    public static IconButton IconButton(string icon, string tooltip, Intent intent, string? key = null)
        => new(key ?? Slug("btn", tooltip), icon, tooltip, Intent: intent, AutomationName: tooltip);

    public static Field Field(string label, FieldKind kind = FieldKind.Text, string? placeholder = null, string? key = null)
        => new(key ?? Slug("field", label), label ?? string.Empty, kind, placeholder, AutomationName: label ?? string.Empty);

    public static TagPill StatusPill(StatusKind status, string label) => status switch
    {
        StatusKind.Done => new(label, "done", Icons.Check),
        StatusKind.Working => new(label, "working", Icons.LoaderCircle),
        StatusKind.Error => new(label, "error", Icons.TriangleAlert),
        StatusKind.NeedsYou => new(label, "accent", Icons.Hand),
        _ => new(label, "neutral"),
    };

    public static Command Sends<TSignal>(TSignal signal) where TSignal : Signal
        => ScreenCommands.Sends(signal);

    private static Node[] Compact(ReadOnlySpan<Node?> items)
    {
        var result = new List<Node>(items.Length);
        foreach (var item in items)
        {
            if (item is not null) { result.Add(item); }
        }
        return [.. result];
    }

    internal static string Slug(string prefix, string text)
    {
        var source = text ?? string.Empty;
        Span<char> chars = stackalloc char[Math.Min(48, source.Length)];
        var len = 0;
        var prevDash = false;
        for (var i = 0; i < source.Length && len < chars.Length; i++)
        {
            var ch = source[i];
            if (char.IsLetterOrDigit(ch)) { chars[len++] = char.ToLowerInvariant(ch); prevDash = false; }
            else if (!prevDash && len > 0) { chars[len++] = '-'; prevDash = true; }
        }
        while (len > 0 && chars[len - 1] == '-') { len--; }
        return len == 0 ? prefix : $"{prefix}:{new string(chars[..len])}";
    }
}
