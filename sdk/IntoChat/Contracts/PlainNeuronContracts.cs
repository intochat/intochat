using System.Reflection;
using IntoChat.Brains;

namespace IntoChat.Contracts;

public static class PlainNeuronContracts
{
    public static bool Is(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.IsInterface
            && (type.IsDefined(typeof(DefaultNeuronTypeAttribute), inherit: false)
                || IsConnection(type)
                || IsScreenContract(type)
                || IsViewReaderContract(type));
    }

    internal static bool IsScreenContract(Type type)
        => string.Equals(type.FullName, "IntoChat.Sdk.UI.Screens.IScreen", StringComparison.Ordinal);

    internal static bool IsViewReaderContract(Type type)
        => string.Equals(type.FullName, "IntoChat.Sdk.UI.Synapses.IViewReader", StringComparison.Ordinal);

    public static bool IsConnection(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.IsInterface && (HasConnectionContractAttribute(type)
            || string.Equals(type.GetCustomAttribute<NeuronAliasAttribute>()?.Alias, "storage", StringComparison.Ordinal));
    }

    private static bool HasConnectionContractAttribute(Type type)
    {
        foreach (var attr in type.GetCustomAttributes(inherit: false))
        {
            if (string.Equals(attr.GetType().FullName, "IntoChat.Contracts.ConnectionContractAttribute", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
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
        if (IsViewReaderContract(contract)) { return "synapse.view"; }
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
