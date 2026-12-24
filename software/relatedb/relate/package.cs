namespace IntoChat.Software.Relatedb.Relate;

[SoftwarePackage("relatedb", "relate", "1.0.0")]
public sealed class RelatePackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("relatedb", "relate");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "RelateDB Property Graph",
        Description = "Idempotent IRelateGraph property graph engine for personal memory topology over FastCDC CIDs.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidedCapabilities = ["storage.graph"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };
}
