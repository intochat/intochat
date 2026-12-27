using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Capabilities.Storage;
using IntoChat.Sdk.Storage;

namespace IntoChat.Host.Runtime;

public sealed class HostStorageMounts : IStorageMounts
{
    private readonly ICapabilityConnections _connections;
    private readonly ICapabilityBindingInterceptor[] _interceptors;

    public HostStorageMounts(
        ICapabilityConnections connections,
        IEnumerable<ICapabilityBindingInterceptor> interceptors)
        : this(connections, [.. interceptors ?? throw new ArgumentNullException(nameof(interceptors))], "runtime")
    {
    }

    private HostStorageMounts(
        ICapabilityConnections connections,
        ICapabilityBindingInterceptor[] interceptors,
        string callerApp)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _interceptors = interceptors;
        CallerApp = callerApp;
    }

    public string CallerApp { get; }

    public HostStorageMounts ForApp(string callerApp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callerApp);
        return new HostStorageMounts(_connections, _interceptors, callerApp);
    }

    public async Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
        => await BindAsync(brain, await SatisfyingAsync(brain, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<StorageMount>> ResolveForAsync(BrainId brain, ItemId item, CancellationToken ct)
    {
        var satisfying = await SatisfyingAsync(brain, ct).ConfigureAwait(false);
        var owner = item.Value is null ? null : satisfying
            .Where(connection => !string.IsNullOrEmpty(connection.Root) && item.Value.StartsWith(connection.Root, StringComparison.Ordinal))
            .OrderByDescending(connection => connection.Root!.Length)
            .FirstOrDefault();
        return await BindAsync(brain, owner is null ? satisfying : [owner], ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<BrainConnection>> SatisfyingAsync(BrainId brain, CancellationToken ct)
    {
        var listed = await _connections.ListInOrder(brain, ct).ConfigureAwait(false);
        return [.. listed.Where(connection => connection.Connected && connection.Provides.Any(provided => provided.Satisfies(Capability.Storage.V1)))];
    }

    private async Task<IReadOnlyList<StorageMount>> BindAsync(
        BrainId brain, IReadOnlyList<BrainConnection> connections, CancellationToken ct)
    {
        if (connections.Count == 0)
        {
            await _connections.RequestConnection(brain, Capability.Storage.V1, CallerApp, ct).ConfigureAwait(false);
            return [];
        }

        var bound = new List<StorageMount>(connections.Count);
        foreach (var connection in connections)
        {
            var implementation = await _connections.Bind<IStorage>(brain, connection.Key, CallerApp, ct).ConfigureAwait(false);
            foreach (var interceptor in _interceptors)
            {
                implementation = interceptor.Wrap(brain, connection, CallerApp, implementation);
            }
            bound.Add(new StorageMount(connection.Key, connection.Label, implementation, InferSourceKind(connection.Key, connection.Label)));
        }

        return bound;
    }

    private static StorageSourceKind InferSourceKind(string key, string label)
    {
        var combined = $"{key} {label}".ToLowerInvariant();
        if (combined.Contains("gdrive", StringComparison.Ordinal) || combined.Contains("google", StringComparison.Ordinal))
        {
            return StorageSourceKind.GoogleDrive;
        }
        if (combined.Contains("mesh", StringComparison.Ordinal))
        {
            return StorageSourceKind.Mesh;
        }
        if (combined.Contains("local-cloud", StringComparison.Ordinal) || combined.Contains("workspace", StringComparison.Ordinal))
        {
            return StorageSourceKind.Workspace;
        }
        if (combined.Contains("cloud", StringComparison.Ordinal))
        {
            return StorageSourceKind.Cloud;
        }
        if (combined.Contains("local", StringComparison.Ordinal))
        {
            return StorageSourceKind.LocalPc;
        }
        return StorageSourceKind.Workspace;
    }
}

public sealed class HostBrokerStorageOwners(HostStorageMounts mounts) : IStorageOwnerSource
{
    private readonly HostStorageMounts _mounts = mounts ?? throw new ArgumentNullException(nameof(mounts));

    public StorageOwner For(BrainId brain, string origin)
    {
        var scoped = _mounts.ForApp(string.IsNullOrWhiteSpace(origin) ? "runtime" : origin);
        return async (item, ct) =>
        {
            var candidates = await scoped.ResolveForAsync(brain, item, ct).ConfigureAwait(false);
            switch (candidates.Count)
            {
                case 0: throw new Unavailable(item);
                case 1: return candidates[0];
            }

            StorageMount? owner = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    _ = await candidate.Storage.Stat(item, ct).ConfigureAwait(false);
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
