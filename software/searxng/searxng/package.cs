using IntoChat.Software;

namespace IntoChat.Software.SearXng.SearXng;

[SoftwarePackage("searxng", "searxng", "2025.4.0")]
public sealed class SearXngPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("searxng", "searxng"), "2025.4.0")
    {
        Title = "SearXNG Metasearch",
        Description = "Privacy-respecting self-hosted metasearch engine for IntoChat Web Search.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "docker.io/searxng/searxng:2026.11.14-6ae7c6cb8",
        Hosting = new SoftwareHosting(
            ResourceName: "searxng",
            Endpoints: [new("http", TargetPort: 8080)],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["ISearch"],
    };
}
