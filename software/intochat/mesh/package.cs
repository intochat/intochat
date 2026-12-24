namespace IntoChat.Software.IntoChat.Mesh;

[SoftwarePackage("intochat", "mesh", "1.0.0")]
public sealed class MeshPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "mesh");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        Title = "Sovereign Mesh Transport",
        Description = "Peer-to-peer mTLS (:7443), WireGuard tunnel, LAN beacon, and BlindMeshRelay sync transport.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "mesh",
            Endpoints: [new("mesh", TargetPort: 7443, HostPort: 7443)],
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
