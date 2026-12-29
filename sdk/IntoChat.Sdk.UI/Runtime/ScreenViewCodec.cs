using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Sdk.UI.Runtime;

internal readonly record struct ScreenChildEntry(NeuronId Id);

internal static class ScreenViewCodec
{
    public const int MaxViewBytes = 2 * 1024 * 1024;

    public static JsonElement EncodeValidatedView(string alias, View view)
    {
        var wire = RuntimeProtocol.SerializeToElement(view, typeof(View));
        if (Encoding.UTF8.GetByteCount(wire.GetRawText()) > MaxViewBytes)
        {
            throw new InvalidOperationException($"The view of '{alias}' exceeds the {MaxViewBytes}-byte cap.");
        }

        if (ViewNodes.DeclaresBy(wire))
        {
            throw new InvalidOperationException($"The view of '{alias}' declares the host-reserved 'by' in a command's args.");
        }

        ViewValidation.ValidateNoEmojiTofu(wire);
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

    private static readonly ConcurrentDictionary<Type, string> ContractTypeCache = new();

    public static string TypeOf(Type contract)
        => ContractTypeCache.GetOrAdd(contract, static type =>
            PlainNeuronContracts.TypeOf(type)
            ?? type.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? type.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? throw new InvalidOperationException($"{type.Name} names no neuron type."));
}
