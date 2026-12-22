using IntoChat.Software;

namespace IntoChat.Software.Relatedb.Relate;

[SoftwarePackage("relatedb", "relate", "1.0.0")]
public sealed class RelatePackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("relatedb", "relate"), "1.0.0")
    {
        Title = "RelateDB Property Graph",
        Description = "Idempotent IRelate property graph engine tailing Postgres delta_envelopes by monotonic SequenceId.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidesNeuronAliases = ["IRelate"],
        Requires = [new SoftwareId("electric-sql", "pglite")],
    };
}
