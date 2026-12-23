using IntoChat.Aspire.Hosting;
using IntoChat.Modules.Configuration;
using IntoChat.Software;
using IntoChat.Software.Hanzhad.CiRunners;

namespace IntoChat.CiRunners.Hosting;

public static class CiRunnerHosting
{
    public static readonly SoftwareId SoftwareId = CiRunnersPackage.Descriptor.Id;

    public static SoftwareDescriptor DefaultDescriptor => CiRunnersPackage.Descriptor;

    public static IResourceBuilder<ContainerResource> AddSelfHostedCiRunners(this IDistributedApplicationBuilder builder)
        => builder.AddSoftwareFromPackage<CiRunnersPackage>();
}

public sealed class CiRunnerModuleHosting : ModuleHosting<IntoChat.Provisioning.ProvisioningModule>
{
    public override IntoChat.Modules.Options.ModuleId Module { get; } = new(CiRunnersModule.ManifestName);

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var section = ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName);
        if (brain.ApplicationBuilder.Configuration[$"{section}:HttpEndpoint"] is { Length: > 0 } endpoint)
        {
            brain.AddProjection(new Variable(ModuleConfiguration.EnvironmentName($"{section}:HttpEndpoint"), endpoint));
        }
    }

    private sealed class Variable(string name, string value) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => ResourceBuilderExtensions.WithEnvironment(builder, name, value);
    }
}
