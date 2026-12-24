using IntoChat.Capabilities;

namespace IntoChat.Mesh;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class MeshSoftware : ISoftware
{
    public const string ManifestName = "mesh";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Direct Peer Transport",
        Description = "Optional direct mTLS (:7443) peer-to-peer envelope transport and device pairing.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MeshSoftware),
        Provides = [new CapabilityId("mesh", 1)],
        Hosting = new SoftwareHosting(
            ResourceName: ManifestName,
            Endpoints: [new(ManifestName, TargetPort: 7443, HostPort: 7443)],
            Environment: new Dictionary<string, string>
            {
                ["IntoChatOS__Modules__mesh__Options__Enabled"] = "true",
                ["IntoChatOS__Modules__mesh__Options__MeshPort"] = "7443",
                ["IntoChatOS__Modules__mesh__Options__Tls13Only"] = "true",
            },
            ExplicitStart: true,
            OptionsSection: "IntoChatOS:Modules:mesh:Options"),
    };
}
