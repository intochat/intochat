using IntoChat.Software;

namespace IntoChat.Software.OnePassword.Connect;

[SoftwarePackage("1password", "connect", "1.7.3")]
public sealed class OnePasswordConnectPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("1password", "connect"), "1.7.3")
    {
        Title = "1Password Connect",
        Description = "Self-hosted 1Password Connect API server for secret injection.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "1password/connect-api:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "onepassword-connect",
            Endpoints: [new("http", TargetPort: 8080)],
            Volumes: [new("onepassword-connect-data", "/home/opuser/.op/data")],
            ExplicitStart: true),
        ProvidesNeuronAliases = ["IOnePasswordConnect"],
    };
}
