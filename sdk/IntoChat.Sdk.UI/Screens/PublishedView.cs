using System.Text.Json;
using IntoChat.Sdk.UI.Runtime;

namespace IntoChat.Sdk.UI.Screens;

[GenerateSerializer, Immutable, Alias("ui.published-view")]
public sealed record PublishedView([property: Id(0)] string Alias, [property: Id(1)] long Generation, [property: Id(2)] JsonElement View);

public static class PublishedViews
{
    public static Command CommandAt(this PublishedView view, string key, string? value = null)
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

public sealed class ActivationRefusedException : InvalidOperationException
{
    public const string Stale = "Stale";
    public const string UnknownNode = "UnknownNode";
    public const string NoEmit = "NoEmit";
    public const string UnknownChild = "UnknownChild";
    public const string NoChildren = "NoChildren";
    public const string SlotUnbound = "slot.unbound";
    public const string Unspecified = "Unspecified";

    public ActivationRefusedException(string reason) : base($"The activation was refused: {reason}.") => Reason = reason;
    public ActivationRefusedException(string reason, string message) : base(message) => Reason = reason;
    public ActivationRefusedException() : this(Unspecified) { }
    public ActivationRefusedException(string message, Exception inner) : base(message, inner) => Reason = Unspecified;

    public string Reason { get; }
}
