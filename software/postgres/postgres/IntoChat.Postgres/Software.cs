using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Data;
using IntoChat.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Postgres;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Modules.Postgres.Tables.Signals;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace IntoChat.Postgres;

[SoftwarePackage("postgres", ManifestName, "17.5.0")]
public sealed class PostgresSoftware : ISoftware<PostgresDataOptions, PostgresDataOptionsValidator>
{
    public const string ManifestName = "postgres";
    public const string ConnectionName = "postgres";
    public const string ProviderName = "Npgsql";
    public const string DataSourceKey = "IntoChat.Modules.Postgres";

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("postgres", "Postgres")
        .RequiresSecret("ConnectionString")
        .OffersSecret("AdminConnection");

    public static ConnectorDefinition Connector { get; } = new("postgres", "Postgres", ["connection-string"], ["postgres"])
    {
        Neurons = [typeof(IPostgresServer), typeof(ITable)],
        Signals = [typeof(TableDefined), typeof(RowUpserted), typeof(RowDeleted)],
    };

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("postgres", ManifestName), "17.5.0")
    {
        SoftwareType = typeof(PostgresSoftware),
        ConfigureServicesAction = ConfigureServices,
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
        Provides = [Capability.Storage.V1],
        ProvidedCapabilities = ["storage.state", "storage.sql", "storage.vector"],
    };

    public static void BindOptions(PostgresDataOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IGraphBCsrStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new GraphBCsrPostgresStore(ds)
                : new InMemoryGraphBCsrStore());

        services.TryAddSingleton<IMemoryStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresMemoryStore(ds)
                : new InMemoryMemoryStore());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IntoChat.Orleans.IOrleansStorageProvider, PostgresOrleansStorageProvider>());
    }
}
