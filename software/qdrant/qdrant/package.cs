using IntoChat.Software;

namespace IntoChat.Software.Qdrant.Qdrant;

[SoftwarePackage("qdrant", "qdrant", "1.13.4")]
public sealed class QdrantPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("qdrant", "qdrant"), "1.13.4")
    {
        Title = "Qdrant Vector Index",
        Description = "Optional high-scale external IVectorIndex provider running in an isolated OCI container.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "qdrant/qdrant:latest",
        ProvidesNeuronAliases = ["IVectorIndex"],
    };
}
