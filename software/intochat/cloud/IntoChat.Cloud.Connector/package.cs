using IntoChat.Modules.Devices.Link;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.IntoChat.Cloud;

[SoftwarePackage("intochat", "cloud", "1.0.0")]
public sealed class IntoChatCloudSoftware : ISoftware<IntoChatCloudOptions>
{
    public static readonly SoftwareId PackageId = new("intochat", "cloud");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Cloud",
        Description = "IntoChat Cloud control plane (Auth, Billing, Compute, Mesh relay, Organisations, Integrations broker).",
        Isolation = SoftwareIsolation.HostTrusted,
        OciImage = "ghcr.io/intochat/cloud-host:latest",
        Hosting = new SoftwareHosting(
            ResourceName: "intochat-cloud",
            Endpoints: [new("https", TargetPort: 8443)],
            ExplicitStart: true,
            OptionsSection: "IntoChatOS:Modules:cloud:Options"),
        ProvidedCapabilities = ["cloud.control-plane", "cloud.compute", "cloud.mesh-relay", "cloud.integrations-broker"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IntoChatCloudOptions>()
            .Bind(configuration.GetSection(Descriptor.Hosting!.OptionsSection!))
            .ValidateOnStart();

        services.TryAddSingleton<IIntegrationCloudBroker>(static sp =>
            new CloudIntegrationBroker(
                sp.GetService<IHttpClientFactory>()?.CreateClient("intochat-cloud") ?? new HttpClient(),
                sp.GetRequiredService<IDeviceLinkCredentialsProvider>()));
    }
}
