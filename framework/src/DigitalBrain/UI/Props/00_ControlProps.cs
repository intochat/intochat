using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>A control neuron whose props are <typeparamref name="TProps"/>: it ties <c>Child&lt;TChild, TProps&gt;(key, props)</c> to the child's own props record.</summary>
/// <typeparam name="TProps">The props record the parent writes on the control's child node.</typeparam>
#pragma warning disable CA1040 // A marker: the constraint is the whole point.
public interface IControl<TProps> where TProps : ControlProps;
#pragma warning restore CA1040

/// <summary>
/// A control's props: the setup its parent decides, written on the child node in the parent's view (<c>Child&lt;TChild&gt;(key, props)</c>)
/// and re-rendered with the parent. The child neuron stores only what the user changes. A command routed through the parent to a child
/// whose props are disabled is refused with <see cref="Disabled"/>.
/// </summary>
/// <param name="IsEnabled">False draws the control disabled, and the parent refuses every command routed to it.</param>
/// <param name="AutomationName">The accessible name; null falls back to the label or header, then the child key.</param>
public abstract record ControlProps(bool IsEnabled = true, string? AutomationName = null)
{
    /// <summary>The refusal reason of a command to a child whose props are disabled.</summary>
    public const string Disabled = "control.disabled";

    /// <summary>The refusal reason of a command sent to a screen's child by anything but its parent: a child takes commands only through its parent's gates.</summary>
    public const string NotFromParent = "control.notFromParent";
}


/// <summary>
/// Props through which the parent answers a command routed to its child itself. The parent's Send asks them about every command after
/// <see cref="ICommandGate"/> and before the child is reached; a command they redirect runs on the parent (".") in the same call, as
/// the person's own press. A control whose change is an act of its parent (a consent switch, a form the parent submits) carries the
/// parent's command here, the way a button does, instead of the parent following the child's signal: a reaction is never the person
/// in person.
/// </summary>
public interface ICommandRedirect
{
    /// <summary>The parent's own command for <paramref name="signal"/> with <paramref name="args"/>, or null to pass it to the child.</summary>
    /// <param name="signal">The command's signal alias.</param>
    /// <param name="args">The command's arguments as wire JSON, if any.</param>
    Command? RedirectOf(string signal, JsonElement? args);
}

/// <summary>Builds the parent's own command a control's change is.</summary>
public static class CommandRedirects
{
    /// <summary><paramref name="command"/> addressed to the parent itself, its args with <paramref name="name"/> set to <paramref name="value"/>.</summary>
    public static Command With(Command command, string name, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var args = command.Args is { ValueKind: JsonValueKind.Object } given
            ? System.Text.Json.Nodes.JsonObject.Create(given) ?? []
            : [];
        args[name] = System.Text.Json.Nodes.JsonNode.Parse(value.GetRawText());
        // Read back from the node's own JSON text: no reflection-based serializer (trim and AOT safe).
        using var json = JsonDocument.Parse(args.ToJsonString());
        return new Command(".", command.Signal, json.RootElement.Clone());
    }
}


/// <summary>
/// Props that check a command routed to their child. The parent's Send asks them about every command before the child is reached, because
/// what the check needs (the items, the mode) is the parent's: the child stores only what the user changes.
/// </summary>
public interface ICommandGate
{
    /// <summary>The refusal reason of <paramref name="signal"/> with <paramref name="args"/>, or null to pass it to the child.</summary>
    /// <param name="signal">The command's signal alias.</param>
    /// <param name="args">The command's arguments as wire JSON, if any.</param>
    string? RefusalOf(string signal, JsonElement? args);
}


// Hashes a list's items in order with the same comparer SequenceEqual uses, so two lists of one length with different items hash apart.
internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }
}

