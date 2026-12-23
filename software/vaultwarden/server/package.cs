using IntoChat.Software;

namespace IntoChat.Software.Vaultwarden.Server;

[SoftwarePackage("vaultwarden", "server", "1.33.2")]
public sealed class VaultwardenPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("vaultwarden", "server"), "1.33.2")
    {
        Title = "Vaultwarden",
        Description = "Self-hosted Bitwarden-compatible password and secret vault server.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "vaultwarden/server:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "vaultwarden",
            Endpoints: [new("http", TargetPort: 80)],
            Volumes: [new("vaultwarden-data", "/data")],
            Environment: new Dictionary<string, string> { ["SIGNUPS_ALLOWED"] = "true" },
            ExplicitStart: true),
        ProvidesNeuronAliases = ["IVaultwarden"],
    };
}
