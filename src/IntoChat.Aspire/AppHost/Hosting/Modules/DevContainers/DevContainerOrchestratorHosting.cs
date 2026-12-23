using IntoChat.Software;
using IntoChat.Software.Hanzhad.DevContainers;

namespace IntoChat.Aspire.Hosting;

public static class DevContainerOrchestratorHosting
{
    public static readonly SoftwareId SoftwareId = DevContainersPackage.Descriptor.Id;

    public static SoftwareDescriptor DefaultDescriptor => DevContainersPackage.Descriptor;

    public static IResourceBuilder<ContainerResource> AddDevContainerOrchestrator(this IDistributedApplicationBuilder builder)
        => builder.AddSoftwareFromPackage<DevContainersPackage>();
}
