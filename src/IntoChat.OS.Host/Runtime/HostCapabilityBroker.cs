using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Broker;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Runtime;

public enum HostCapabilityConnectionMode
{
    ManyConnections,
    OneConnection,
}

public sealed class HostCapabilityRegistry
{
    private readonly Dictionary<CapabilityId, Entry> _entries = [];

    public HostCapabilityRegistry()
    {
        Register(Capability.Storage.V1, typeof(IStorage), HostCapabilityConnectionMode.ManyConnections);
        Register(Capability.Secrets.V1, typeof(ISecrets), HostCapabilityConnectionMode.OneConnection);
        Register(Capability.Identity.V1, typeof(IIdentity), HostCapabilityConnectionMode.OneConnection);
        AcceptBinding(Capability.Identity.V1, typeof(IGrants));
        AcceptBinding(Capability.Identity.V1, typeof(ISessions));
        AcceptBinding(Capability.Identity.V1, typeof(IIdentityProvider));
    }

    public void Register(CapabilityId capability, Type? contract, HostCapabilityConnectionMode mode)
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

    public bool IsSingle(CapabilityId capability)
        => _entries.TryGetValue(capability, out var entry) && entry.Mode == HostCapabilityConnectionMode.OneConnection;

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

    private sealed record Entry(Type? Contract, HostCapabilityConnectionMode Mode)
    {
        public List<Type> Bindings { get; } = [];
    }
}

public sealed class HostCapabilityBroker : ICapabilityBroker
{
    private readonly HostCapabilityRegistry _registry;
    private readonly ICapabilityConnections _connections;
    private readonly IServiceProvider _services;
    private readonly ICapabilityBindingInterceptor[] _interceptors;

    public HostCapabilityBroker(
        HostCapabilityRegistry registry,
        ICapabilityConnections connections,
        IServiceProvider services,
        IEnumerable<ICapabilityBindingInterceptor> interceptors)
        : this(registry, connections, services, [.. interceptors ?? throw new ArgumentNullException(nameof(interceptors))], "runtime")
    {
    }

    private HostCapabilityBroker(
        HostCapabilityRegistry registry,
        ICapabilityConnections connections,
        IServiceProvider services,
        ICapabilityBindingInterceptor[] interceptors,
        string callerApp)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(services);
        _registry = registry;
        _connections = connections;
        _services = services;
        _interceptors = interceptors;
        CallerApp = callerApp;
    }

    public string CallerApp { get; }

    public HostCapabilityBroker ForApp(string callerApp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callerApp);
        return new HostCapabilityBroker(_registry, _connections, _services, _interceptors, callerApp);
    }

    public Task<TCapability> Resolve<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
    {
        _ = brain;
        _ = ct;
        var capability = _registry.CapabilityOf(typeof(TCapability));
        if (!_registry.IsSingle(capability))
        {
            throw new InvalidOperationException($"{capability} is a many-connection capability; use ResolveAll.");
        }

        var registered = _services.GetKeyedServices<TCapability>(capability.ToString()).ToList();
        if (registered.Count > 0)
        {
            return Task.FromResult(registered[^1]);
        }

        if (_services.GetService<TCapability>() is { } unkeyed)
        {
            return Task.FromResult(unkeyed);
        }

        throw new InvalidOperationException($"No implementation of {capability} is registered; the host registers one keyed '{capability}'.");
    }

    public async Task<IReadOnlyList<CapabilityConnection<TCapability>>> ResolveAll<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
        => await Bind<TCapability>(brain, _registry.CapabilityOf(typeof(TCapability)), await Satisfying(brain, typeof(TCapability), ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<CapabilityConnection<IStorage>>> ResolveFor(BrainId brain, ItemId item, CancellationToken ct)
    {
        var satisfying = await Satisfying(brain, typeof(IStorage), ct).ConfigureAwait(false);
        var owner = item.Value is null ? null : satisfying
            .Where(connection => !string.IsNullOrEmpty(connection.Root) && item.Value.StartsWith(connection.Root, StringComparison.Ordinal))
            .OrderByDescending(connection => connection.Root!.Length)
            .FirstOrDefault();
        return await Bind<IStorage>(brain, Capability.Storage.V1, owner is null ? satisfying : [owner], ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<BrainConnection>> Satisfying(BrainId brain, Type contract, CancellationToken ct)
    {
        var capability = _registry.CapabilityOf(contract);
        var listed = await _connections.ListInOrder(brain, ct).ConfigureAwait(false);
        return [.. listed.Where(connection => connection.Connected && connection.Provides.Any(provided => provided.Satisfies(capability)))];
    }

    private async Task<IReadOnlyList<CapabilityConnection<TCapability>>> Bind<TCapability>(
        BrainId brain, CapabilityId capability, IReadOnlyList<BrainConnection> connections, CancellationToken ct) where TCapability : class
    {
        if (connections.Count == 0)
        {
            await _connections.RequestConnection(brain, capability, CallerApp, ct).ConfigureAwait(false);
            return [];
        }

        var bound = new List<CapabilityConnection<TCapability>>(connections.Count);
        foreach (var connection in connections)
        {
            var implementation = await _connections.Bind<TCapability>(brain, connection.Key, CallerApp, ct).ConfigureAwait(false);
            foreach (var interceptor in _interceptors)
            {
                implementation = interceptor.Wrap(brain, connection, CallerApp, implementation);
            }
            bound.Add(new CapabilityConnection<TCapability>(connection.Key, connection.Label, implementation));
        }

        return bound;
    }
}

public sealed class HostBrokerStorageOwners(HostCapabilityBroker broker) : IStorageOwnerSource
{
    private readonly HostCapabilityBroker _broker = broker ?? throw new ArgumentNullException(nameof(broker));

    public StorageOwner For(BrainId brain, string origin)
    {
        var scopedBroker = _broker.ForApp(string.IsNullOrWhiteSpace(origin) ? "runtime" : origin);
        return async (item, ct) =>
        {
            var candidates = await scopedBroker.ResolveFor(brain, item, ct).ConfigureAwait(false);
            switch (candidates.Count)
            {
                case 0: throw new Unavailable(item);
                case 1: return candidates[0];
            }

            CapabilityConnection<IStorage>? owner = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    _ = await candidate.Capability.Stat(item, ct).ConfigureAwait(false);
                    if (owner is not null) { throw new Conflict(item); }
                    owner = candidate;
                }
                catch (StorageException error) when (error is NotFound or Denied or Unsupported)
                {
                    _ = error;
                }
            }

            return owner ?? throw new NotFound(item);
        };
    }
}
