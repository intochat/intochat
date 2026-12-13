using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.Mesh.Hosting;

/// <summary>
/// Sovereign zero-sidecar Aspire hosting helpers configuring native Kestrel <c>:7443</c> TLS 1.3 Mutual TLS
/// and direct P2P WireGuard peer options without third-party coordination containers or SaaS DERP dependencies.
/// </summary>
public static class SovereignMeshHosting
{
    public const int DefaultMeshPort = 7443;

    public static IResourceBuilder<TResource> WithSovereignMesh<TResource>(
        this IResourceBuilder<TResource> target,
        int meshPort = DefaultMeshPort,
        string? bindAddress = "127.0.0.1",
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

        if (!string.IsNullOrWhiteSpace(bindAddress))
        {
            builder = builder.WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:BindAddress"), bindAddress.Trim());
        }

        if (!string.IsNullOrWhiteSpace(socks5ProxyUri))
        {
            builder = builder.WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:Socks5ProxyUri"), socks5ProxyUri.Trim());
        }

        if (!string.IsNullOrWhiteSpace(shardStorageDirectory))
        {
            builder = builder.WithEnvironment(ModuleConfiguration.EnvironmentName($"{section}:ShardStorageDirectory"), shardStorageDirectory.Trim());
        }

        return builder;
    }
}

public sealed class MeshModuleHosting : ModuleHosting<MeshModule>
{
    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
    }
}
