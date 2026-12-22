using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigitalBrain.UI;

[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Type marker binding child neuron to TProps.")]
public interface IControl<TProps> where TProps : ControlProps;

public abstract record ControlProps(bool IsEnabled = true, string? AutomationName = null)
{
    public const string Disabled = "control.disabled";
    public const string NotFromParent = "control.notFromParent";
}

public interface ICommandRedirect
{
    Command? RedirectOf(string signal, JsonElement? args);
}

public static class CommandRedirects
{
    public static Command With(Command command, string name, JsonElement value)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var args = command.Args is { ValueKind: JsonValueKind.Object } given
            ? JsonObject.Create(given) ?? []
            : [];
        args[name] = JsonNode.Parse(value.GetRawText());
        using var json = JsonDocument.Parse(args.ToJsonString());
        return new Command(".", command.Signal, json.RootElement.Clone());
    }
}

public interface ICommandGate
{
    string? RefusalOf(string signal, JsonElement? args);
}

internal static class SequenceHash
{
    public static int Of<T>(IEnumerable<T> items)
    {
        var hash = new HashCode();
        foreach (var item in items) { hash.Add(item); }
        return hash.ToHashCode();
    }

    public static bool Equal<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
        => ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}
