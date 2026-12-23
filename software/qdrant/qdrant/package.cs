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
        Hosting = new SoftwareHosting(
            ResourceName: "qdrant",
            Endpoints: [new("http", TargetPort: 6333), new("grpc", TargetPort: 6334)],
            Volumes: [new("intochat-qdrant-storage", "/qdrant/storage")],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["IVectorIndex"],
    };
}
