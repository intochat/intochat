using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Cloud;

[SoftwarePackage("intochat", "cloud", "1.0.0")]
public sealed class IntoChatCloudSoftware : ISoftware<IntoChatCloudOptions>
{
    public static readonly SoftwareId PackageId = new("intochat", "cloud");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Cloud",
        Description = "IntoChat Cloud control plane (Auth, Billing, Compute, Mesh relay, Organisations).",
        Isolation = SoftwareIsolation.HostTrusted,
        OciImage = "ghcr.io/intochat/cloud-host:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "intochat-cloud",
            Endpoints: [new("https", TargetPort: 8443)],
            ExplicitStart: true,
            OptionsSection: "IntoChatOS:Modules:cloud:Options"),
        ProvidedCapabilities = ["cloud.control-plane", "cloud.compute", "cloud.mesh-relay"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IntoChatCloudOptions>()
            .Bind(configuration.GetSection(Descriptor.Hosting!.OptionsSection!))
            .ValidateOnStart();
    }
}
