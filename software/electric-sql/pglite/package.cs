using IntoChat.Software;

namespace IntoChat.Software.ElectricSql.Pglite;

[SoftwarePackage("electric-sql", "pglite", "0.2.17")]
public sealed class PglitePackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("electric-sql", "pglite"), "0.2.17")
    {
        Title = "PGlite Local Postgres",
        Description = "Stage-0 embedded PostgreSQL and pgvector server speaking standard Postgres wire protocol for Npgsql.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidesNeuronAliases = ["IPostgresProvider", "IVectorIndex"],
    };
}
