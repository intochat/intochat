using DigitalBrain.Neurons;
using System.Reflection;
using DigitalBrain.Brains;

namespace DigitalBrain.Contracts;

public static class PlainNeuronContracts
{
    public static bool Is(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.IsInterface
            && (type.IsDefined(typeof(DefaultNeuronTypeAttribute), inherit: false)
                || IsConnection(type)
                || IsScreenContract(type)
                || type == typeof(Units.IViewReader));
    }

    internal static bool IsScreenContract(Type type)
        => string.Equals(type.FullName, "DigitalBrain.IScreen", StringComparison.Ordinal);

    public static bool IsConnection(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.IsInterface && (type.IsDefined(typeof(ConnectionContractAttribute), inherit: false)
            || string.Equals(type.GetCustomAttribute<NeuronAliasAttribute>()?.Alias, "storage", StringComparison.Ordinal));
    }

    public static string? ConnectorOf(string fullKey)
    {
        ArgumentNullException.ThrowIfNull(fullKey);
        return fullKey.Split('/') is [var brain, "connection", var connector, var id] && NeuronAddress.IsBrainId(brain) && connector.Length > 0 && id.Length > 0
            ? Uri.UnescapeDataString(connector) : null;
    }

    public static string? TypeOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (IsScreenContract(contract)) { return "screen"; }
        if (contract == typeof(Units.IViewReader)) { return "synapse.view"; }
        return Is(contract) ? contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type : null;
    }

    public static NeuronId IdOf(Type contract, string fullKey)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullKey);
        var type = TypeOf(contract)
            ?? (IsConnection(contract)
                ? ConnectorOf(fullKey) ?? throw new ArgumentException($"{contract.Name} addresses a connection: '{fullKey}' is not a connection key.", nameof(fullKey))
                : throw new ArgumentException($"{contract.Name} is not a plain neuron contract.", nameof(contract)));
        var brain = NeuronAddress.ScopeOf(fullKey) ?? throw new ArgumentException($"'{fullKey}' names no brain: a plain neuron key is {{brain}}/{{key}}.", nameof(fullKey));
        return new NeuronId(new BrainId(brain), type, fullKey[(brain.Length + 1)..]);
    }
}
