using System.Globalization;
using IntoChat.Modules.Configuration;
using IntoChat.Aspire.Hosting;
using IntoChat.Software;
using IntoChat.Software.IntoChat.Mesh;

namespace IntoChat.Mesh.Hosting;

public static class SovereignMeshHosting
{
    public const int DefaultMeshPort = 7443;

    public static SoftwareDescriptor DefaultDescriptor => MeshPackage.Descriptor;

    public static IResourceBuilder<TResource> WithSovereignMesh<TResource>(
        this IResourceBuilder<TResource> target,
        int meshPort = DefaultMeshPort,
        string? bindAddress = "0.0.0.0",
        string? socks5ProxyUri = null,
        string? shardStorageDirectory = null,
        bool tls13Only = true)
        where TResource : IResourceWithEnvironment
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);
        var section = ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName);
        var builder = target
            .WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:Enabled"), "true")
            .WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:MeshPort"), meshPort.ToString(CultureInfo.InvariantCulture))
            .WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:Tls13Only"), tls13Only ? "true" : "false");
        builder = ApplyOptionalSetting(builder, section, "BindAddress", bindAddress);
        builder = ApplyOptionalSetting(builder, section, "Socks5ProxyUri", socks5ProxyUri);
        return ApplyOptionalSetting(builder, section, "ShardStorageDirectory", shardStorageDirectory);
    }

    private static IResourceBuilder<TResource> ApplyOptionalSetting<TResource>(
        IResourceBuilder<TResource> builder, string section, string key, string? value)
        where TResource : IResourceWithEnvironment
        => string.IsNullOrWhiteSpace(value)
            ? builder
            : builder.WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:{key}"), value.Trim());
}

public sealed class MeshModuleHosting : ModuleHosting<IntoChat.Modules.Infrastructure.InfrastructureModule>
{
    public override IntoChat.Modules.Options.ModuleId Module { get; } = new(MeshModule.ManifestName);
    public override void Configure(IntoChatOSBuilder brain) => ArgumentNullException.ThrowIfNull(brain);
}
