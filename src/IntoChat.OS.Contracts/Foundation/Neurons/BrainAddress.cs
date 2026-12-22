using System.Reflection;
using DigitalBrain.Contracts;

namespace DigitalBrain.Neurons;

internal static class BrainAddress
{
    public static NeuronId IdOf(BrainId brain, Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        EnsureInterface(contract);
        if (PlainNeuronContracts.IsConnection(contract))
        {
            if (DefaultNeuronKeyAttribute.Of(contract) is { } defaultConnectionKey)
            {
                return IdOf(brain, contract, defaultConnectionKey);
            }
            throw new InvalidOperationException(
                $"{contract.Name} is a connection contract and requires an explicit connection key.");
        }
        if (PlainNeuronContracts.IsScreenContract(contract))
        {
            throw new InvalidOperationException(
                $"{contract.Name} addresses screens and requires an explicit screen key.");
        }
        var type = TypeOf(contract);
        var key = DefaultNeuronKeyAttribute.Of(contract) ?? "default";
        return NormalizeKey(brain, type, key);
    }

    public static NeuronId IdOf(BrainId brain, Type contract, string key)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        EnsureInterface(contract);

        if (PlainNeuronContracts.IsConnection(contract))
        {
            var relative = StripBrainPrefix(brain, key);
            var fullKey = $"{brain.Value}/{relative}";
            var connector = PlainNeuronContracts.ConnectorOf(fullKey)
                ?? throw new ArgumentException($"{contract.Name} addresses a connection: '{key}' is not a connection key.", nameof(key));
            return new NeuronId(brain, connector, relative);
        }

        if (PlainNeuronContracts.IsScreenContract(contract))
        {
            if (NeuronId.TryParse(key, out var screenId) && screenId.Brain == brain)
            {
                return screenId;
            }
            var relative = StripBrainPrefix(brain, key);
            return relative.IndexOf('/') is > 0 and var slash
                ? new NeuronId(brain, relative[..slash], relative[(slash + 1)..])
                : new NeuronId(brain, relative, "default");
        }

        var type = TypeOf(contract);
        return NormalizeKey(brain, type, key);
    }

    public static string TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        EnsureInterface(contract);
        return DefaultNeuronTypeAttribute.Of(contract)
            ?? PlainNeuronContracts.TypeOf(contract)
            ?? contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type
            ?? throw new InvalidOperationException(
                $"{contract.Name} declares no [DefaultNeuronType] attribute and cannot be resolved without a NeuronId.");
    }

    private static NeuronId NormalizeKey(BrainId brain, string neuronType, string key)
    {
        if (NeuronId.TryParse(key, out var parsed)
            && parsed.Brain == brain
            && string.Equals(parsed.Type, neuronType, StringComparison.Ordinal))
        {
            return parsed;
        }
        return new NeuronId(brain, neuronType, StripBrainPrefix(brain, key));
    }

    private static string StripBrainPrefix(BrainId brain, string key)
    {
        var prefix = brain.Value + "/";
        return key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length
            ? key[prefix.Length..]
            : key;
    }

    private static void EnsureInterface(Type contract)
    {
        if (!contract.IsInterface)
        {
            throw new InvalidOperationException(
                $"{contract.Name} is not an interface. IBrain.Get<T> resolves typed contract interfaces only.");
        }
    }
}
