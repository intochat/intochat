using System.Reflection;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Tools;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

public enum CapabilityConnectionMode
{
    ManyConnections,

    OneConnection,
}

public sealed class CapabilityRegistry
{
    private readonly Dictionary<CapabilityId, Entry> _entries = [];

    public CapabilityRegistry()
    {
        Register(Capability.Storage.V1, typeof(IStorage), CapabilityConnectionMode.ManyConnections);
        Register(Capability.Secrets.V1, typeof(ISecrets), CapabilityConnectionMode.OneConnection);
        Register(Capability.Identity.V1, typeof(IIdentity), CapabilityConnectionMode.OneConnection);
        Register(Capability.Tools.V1, typeof(ITool), CapabilityConnectionMode.ManyConnections);
        Register(LocalCloudProfile.Circle, null, CapabilityConnectionMode.ManyConnections);
    }

    public IReadOnlyCollection<CapabilityId> Capabilities => _entries.Keys;

    public void Register(CapabilityId capability, Type? contract, CapabilityConnectionMode mode)
    {
        if (!_entries.TryAdd(capability, new Entry(contract, mode)))
        {
            throw new InvalidOperationException($"Capability {capability} is already registered.");
        }
    }

    public void AcceptBinding(CapabilityId capability, Type binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!_entries.TryGetValue(capability, out var entry))
        {
            throw new InvalidOperationException($"Cannot accept {binding.FullName} for unknown capability {capability}.");
        }
        if (!entry.Bindings.Contains(binding)) { entry.Bindings.Add(binding); }
    }

    public bool Known(CapabilityId capability) => _entries.ContainsKey(capability);

    public Type? ContractOf(CapabilityId capability) => _entries.TryGetValue(capability, out var entry) ? entry.Contract : null;

    public bool IsSingle(CapabilityId capability)
        => _entries.TryGetValue(capability, out var entry) && entry.Mode == CapabilityConnectionMode.OneConnection;

    public IReadOnlyList<Type> BindingsOf(CapabilityId capability)
        => _entries.TryGetValue(capability, out var entry)
            ? [.. (entry.Contract is null ? [] : new[] { entry.Contract }), .. entry.Bindings]
            : [];

    public CapabilityId CapabilityOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.GetCustomAttribute<CapabilityAttribute>(inherit: false) is { } attribute && Known(attribute.Id)) { return attribute.Id; }
        foreach (var (id, entry) in _entries)
        {
            if (entry.Contract == type || entry.Bindings.Contains(type)) { return id; }
        }
        throw new InvalidOperationException($"{type.FullName} is not a capability contract or an accepted binding of a known capability.");
    }

    private sealed record Entry(Type? Contract, CapabilityConnectionMode Mode)
    {
        public List<Type> Bindings { get; } = [];
    }
}
