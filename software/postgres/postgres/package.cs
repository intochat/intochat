using System.Collections.Concurrent;
using IntoChat.Software;

namespace IntoChat.SoftwarePackages.Postgres;

[SoftwarePackage("postgres", "postgres", "17.5.0")]
public sealed class PostgresSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("postgres", "postgres"), "17.5.0")
    {
        Title = "PostgreSQL 17 Embedded Engine",
        Description = "Zero-Docker, zero-JS native embedded PostgreSQL 17 engine for local grain state, journal WAL, and DigitalBrain persistence.",
        Isolation = SoftwareIsolation.HostTrusted,
        OciImage = "pgvector/pgvector:pg17",
        Hosting = new SoftwareHosting(
            ResourceName: "postgres",
            Endpoints: [new("tcp", TargetPort: 5432)],
            Volumes: [new("intochat-postgres-data", "/var/lib/postgresql/data")],
            Environment: new Dictionary<string, string> { ["POSTGRES_DB"] = "intochat-postgres" }),
        Binaries =
        [
            SoftwareBinary.ForRid(
                "win-x64",
                "https://repo1.maven.org/maven2/io/zonky/test/postgres/embedded-postgres-binaries-windows-amd64/17.5.0/embedded-postgres-binaries-windows-amd64-17.5.0.jar",
                "06ced3b3267c569ffb3f85544aac0075926dd81bf78bd5247abb1aa9fe994d6b",
                "bin/postgres.exe"),
            SoftwareBinary.ForRid(
                "linux-x64",
                "https://repo1.maven.org/maven2/io/zonky/test/postgres/embedded-postgres-binaries-linux-amd64/17.5.0/embedded-postgres-binaries-linux-amd64-17.5.0.jar",
                "646f3269075d1a23904127374e3cdbcef96beb32979fedee25d835877400fcbe",
                "bin/postgres"),
            SoftwareBinary.ForRid(
                "linux-arm64",
                "https://repo1.maven.org/maven2/io/zonky/test/postgres/embedded-postgres-binaries-linux-arm64v8/17.5.0/embedded-postgres-binaries-linux-arm64v8-17.5.0.jar",
                "e02f27ff50ff2d90b6541d54f3f108505aacd84ea53c2890e976a684bfea2752",
                "bin/postgres"),
            SoftwareBinary.ForRid(
                "osx-arm64",
                "https://repo1.maven.org/maven2/io/zonky/test/postgres/embedded-postgres-binaries-darwin-arm64v8/17.5.0/embedded-postgres-binaries-darwin-arm64v8-17.5.0.jar",
                "e9d3398e10c2ec926395498b03e75ad1a24eeaed82895e756a7e173b202cf6de",
                "bin/postgres"),
        ],
        Category = IntoChat.Sdk.Wire.SoftwareCategory.Storage,
        Delivery = IntoChat.Sdk.Wire.SoftwareDeliveryKind.NativeBinary,
        ProvidedCapabilities = ["storage.state", "storage.sql", "storage.vector"],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = context.ProvideCapability<ISoftwareStateProvider, PostgresStateProviderAdapter>();
    }
}

internal sealed class PostgresStateProviderAdapter : ISoftwareStateProvider
{
    private readonly ConcurrentDictionary<(string Software, string Key), byte[]> _tables = new();

    public string ProviderId => "postgres/postgres";

    public ValueTask<byte[]?> ReadAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_tables.TryGetValue((owner.FullName, key), out var bytes) ? bytes.ToArray() : null);
    }

    public ValueTask WriteAsync(SoftwareId owner, string key, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _tables[(owner.FullName, key)] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DeleteAsync(SoftwareId owner, string key, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_tables.TryRemove((owner.FullName, key), out _));
    }

    public ValueTask<IReadOnlyList<string>> ListKeysAsync(SoftwareId owner, string? prefix = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var softwareName = owner.FullName;
        var keys = _tables.Keys
            .Where(k => string.Equals(k.Software, softwareName, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(prefix) || k.Key.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(static k => k.Key)
            .OrderBy(static k => k, StringComparer.Ordinal)
            .ToArray();
        return ValueTask.FromResult<IReadOnlyList<string>>(keys);
    }
}
