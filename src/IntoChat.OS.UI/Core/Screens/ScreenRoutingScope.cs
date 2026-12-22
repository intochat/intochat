using System.Reflection;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace DigitalBrain;

internal sealed record StoredState<TState>(TState? State, PublishedView? View) where TState : class;

internal readonly record struct ScreenChildEntry(NeuronId Id, ControlProps? Props);

internal static class CommandScope
{
    private static readonly AsyncLocal<Frame?> Current = new();

    private sealed record Frame(object Screen, JsonElement Props);

    public static IDisposable Enter(object screen, JsonElement props)
    {
        var outer = Current.Value;
        Current.Value = new Frame(screen, props);
        return new Exit(outer);
    }

    public static JsonElement? PropsFor(object screen) => Current.Value is { } frame && ReferenceEquals(frame.Screen, screen) ? frame.Props : null;

    private sealed class Exit(Frame? outer) : IDisposable
    {
        public void Dispose() => Current.Value = outer;
    }
}

internal static class ScreenViewCodec
{
    public static bool HoldsChildRef(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Array => json.EnumerateArray().Any(HoldsChildRef),
        JsonValueKind.Object => (json.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "neuronRef"
                && json.TryGetProperty("refKind", out var refKind) && refKind.ValueKind == JsonValueKind.String && refKind.GetString() == NeuronRef.ChildKind)
            || json.EnumerateObject().Any(property => HoldsChildRef(property.Value)),
        _ => false,
    };

    public static bool IsLegacyStoredStateEnvelope(JsonElement json, bool stateDeclaresStateProperty)
    {
        var count = 0;
        var hasState = false;
        var hasView = false;
        foreach (var prop in json.EnumerateObject())
        {
            if (++count > 2) { return false; }
            if (string.Equals(prop.Name, "state", StringComparison.OrdinalIgnoreCase)) { hasState = true; }
            else if (string.Equals(prop.Name, "view", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.Null && (prop.Value.ValueKind != JsonValueKind.Object
                    || !HasPropertyIgnoreCase(prop.Value, "alias")
                    || !HasPropertyIgnoreCase(prop.Value, "generation")))
                {
                    return false;
                }
                hasView = true;
            }
            else { return false; }
        }
        return count > 0 && (hasView || (hasState && !stateDeclaresStateProperty));
    }

    private static bool HasPropertyIgnoreCase(JsonElement obj, string name)
    {
        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    public const int MaxViewBytes = 2 * 1024 * 1024;

    public static JsonElement EncodeValidatedView(string alias, View view)
    {
        var wire = PooledJson.Encode(view, typeof(View));
        if (System.Text.Encoding.UTF8.GetByteCount(wire.GetRawText()) > MaxViewBytes)
        {
            throw new InvalidOperationException($"The view of '{alias}' exceeds the {MaxViewBytes}-byte cap.");
        }
        if (ViewNodes.DeclaresBy(wire))
        {
            throw new InvalidOperationException($"The view of '{alias}' declares the host-reserved 'by' in a command's args.");
        }
        return wire;
    }

    public static (string Key, string Tail) ParseTargetPath(string target)
    {
        var path = target.StartsWith("./", StringComparison.Ordinal) ? target[2..] : target;
        var slash = path.IndexOf('/', StringComparison.Ordinal);
        var key = slash < 0 ? path : path[..slash];
        var rest = slash < 0 ? "." : path[(slash + 1)..];
        ScreenExtensions.CheckChildKey(key);
        if (rest != "." && rest.Split('/').Any(hop => hop is "" or "." or ".."))
        {
            throw new ArgumentException($"Target path '{target}' has an empty, '.' or '..' hop.", nameof(target));
        }
        return (key, rest);
    }

    public static NeuronId? ParentIdOf(NeuronId id)
    {
        var slash = id.Key.LastIndexOf('/');
        return slash > 0 && NeuronId.TryParse(id.Key[..slash], null, out var parent) ? parent : null;
    }

    public static string TypeOf(Type contract)
        => PlainNeuronContracts.TypeOf(contract)
            ?? contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? throw new InvalidOperationException($"{contract.Name} names no neuron type.");
}
