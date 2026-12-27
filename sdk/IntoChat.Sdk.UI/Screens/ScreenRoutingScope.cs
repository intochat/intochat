using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Reflection;
using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;

namespace IntoChat.Sdk.UI.Screens;

internal sealed record StoredState<TState>(TState? State, PublishedView? View) where TState : class;

internal readonly record struct ScreenChildEntry(NeuronId Id);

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
        var wire = RuntimeProtocol.SerializeToElement(view, typeof(View));
        if (System.Text.Encoding.UTF8.GetByteCount(wire.GetRawText()) > MaxViewBytes)
        {
            throw new InvalidOperationException($"The view of '{alias}' exceeds the {MaxViewBytes}-byte cap.");
        }
        if (ViewNodes.DeclaresBy(wire))
        {
            throw new InvalidOperationException($"The view of '{alias}' declares the host-reserved 'by' in a command's args.");
        }
        IntoChat.Sdk.UI.Host.Views.ViewValidation.ValidateNoEmojiTofu(wire);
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
