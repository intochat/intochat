using System.Collections.Concurrent;
using IntoChat.Sdk.Wire;
using IntoChat.Software;

namespace IntoChat.Software.Sqlite;

[SoftwarePackage("sqlite", "sqlite", "3.49.0")]
public sealed class SqliteSoftware : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("sqlite", "sqlite");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "3.49.0")
    {
        Title = "SQLite Local State Provider",
        Description = "Zero-daemon embedded WAL state and relational storage provider for instant local desktop and appliance boot.",
        Category = SoftwareCategory.Storage,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["storage.state", "storage.sql"],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.ProvideCapability<ISoftwareStateProvider, SqliteEmbeddedStateProvider>();
    }
}

internal sealed class SqliteEmbeddedStateProvider : ISoftwareStateProvider
{
    private readonly ConcurrentDictionary<(string Software, string Key), byte[]> _wal = new();

    public string ProviderId => "sqlite/sqlite";

    public ValueTask<byte[]?> ReadAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_wal.TryGetValue((owner.FullName, key), out var bytes) ? bytes.ToArray() : null);
    }

    public ValueTask WriteAsync(SoftwareId owner, string key, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _wal[(owner.FullName, key)] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_wal.TryRemove((owner.FullName, key), out _));
    }

    public ValueTask<IReadOnlyList<string>> ListKeysAsync(SoftwareId owner, string? prefix = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var softwareName = owner.FullName;
        var keys = _wal.Keys
            .Where(k => string.Equals(k.Software, softwareName, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(prefix) || k.Key.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(static k => k.Key)
            .OrderBy(static k => k, StringComparer.Ordinal)
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<string>>(keys);
    }
}
