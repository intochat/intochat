using System.Text.Json;
using IntoChat.OS.Units;

namespace IntoChat.OS.UI;

public static class PublishedViews
{
    public static IntoChat.OS.UI.Command CommandAt(this PublishedView view, string key, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var node = ViewNodes.Find(view.View, key) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        var command = ViewNodes.CommandOf(node) ?? throw new ActivationRefusedException(ActivationRefusedException.NoEmit);
        if (value is null) { return command; }
        if (command.Args is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
        {
            throw new ArgumentException($"The command of '{key}' has positional args; a field's value joins object args only.", nameof(value));
        }
        return command with { Args = ViewNodes.Payload(command.Args, value, by: null) };
    }
}
