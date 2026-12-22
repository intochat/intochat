using IntoChat.Software;

namespace IntoChat.Software.IntoChat.DataStudio;

[SoftwarePackage("intochat", "data-studio", "1.0.0")]
public sealed class DataStudioPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "data-studio"), "1.0.0")
    {
        Title = "IntoChat Data Studio",
        Description = "Postgres, RelateDB, CSV, and read-only user .sqlite file explorer built on IQueryTableControl.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IDataStudio"],
        Requires = [new SoftwareId("electric-sql", "pglite"), new SoftwareId("relatedb", "relate")],
        Scripts = ["scripts/data-studio.cs"],
    };
}
