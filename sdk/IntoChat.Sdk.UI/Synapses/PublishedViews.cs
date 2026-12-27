using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json;

namespace IntoChat.Sdk.UI.Synapses;

public static class PublishedViews
{
    public static IntoChat.Sdk.UI.UIWirePrimitives.Command CommandAt(this PublishedView view, string key, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var node = ViewNodes.Find(view.View, key) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode);
        var command = ViewNodes.CommandOf(node, value, key) ?? throw new ActivationRefusedException(ActivationRefusedException.NoEmit);
        if (value is null) { return command; }
        if (command.Args is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) })
        {
            throw new ArgumentException($"The command of '{key}' has positional args; a field's value joins object args only.", nameof(value));
        }
        return command with { Args = ViewNodes.Payload(command.Args, value, by: null) };
    }
}
