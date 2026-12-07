using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.Mesh.Hosting;

/// <summary>
/// Self-hosted BSD-3 Headscale WireGuard coordination server container resource for .NET Aspire.
/// Configured with a default-deny ACL permitting ONLY TCP <c>:7443</c> (the mTLS Mesh port) between <c>tag:intochat-peer</c> nodes.
/// </summary>
public sealed class HeadscaleResource(string name) : ContainerResource(name), IResourceWithServiceDiscovery
{
    public const string DefaultImage = "headscale/headscale";
    public const string DefaultTag = "0.25.1";
    public const string HttpEndpointName = "http";
    public const int ControlPort = 8080;
    public const int MetricsPort = 9090;

    public EndpointReference ControlEndpoint => new(this, HttpEndpointName);
}

/// <summary>
/// Userspace Tailscale sidecar container (<c>TS_USERSPACE=true</c>, zero <c>NET_ADMIN</c>, zero <c>/dev/net/tun</c>)
/// exposing a loopback-only SOCKS5 proxy (<c>127.0.0.1:1055</c>) for outbound Mesh calls and forwarding ONLY inbound <c>:7443</c>.
/// </summary>
public sealed class UserspaceTailscaleSidecarResource(string name) : ContainerResource(name)
{
    public const string DefaultImage = "tailscale/tailscale";
    public const string DefaultTag = "stable";
    public const int DefaultSocks5Port = 1055;
    public const int DefaultMeshPort = 7443;
}

public static class HeadscalePolicyBuilder
{
    /// <summary>
    /// Generates a strict default-deny Headscale HuJSON ACL policy allowing ONLY <c>tag:intochat-peer</c> nodes
    /// to reach TCP <paramref name="meshPort"/> (default <c>7443</c>). SSH, admin ports, Owner UI ports, and arbitrary sockets are denied.
    /// </summary>
    public static string BuildDefaultDenyMeshPolicy(int meshPort = UserspaceTailscaleSidecarResource.DefaultMeshPort, string peerOwner = "intochat@")
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerOwner);

        var policy = new
        {
            tagOwners = new Dictionary<string, string[]>
            {
                ["tag:intochat-peer"] = [peerOwner],
            },
            acls = new[]
            {
                new
                {
                    action = "accept",
                    proto = "tcp",
                    src = new[] { "tag:intochat-peer" },
                    dst = new[] { $"tag:intochat-peer:{meshPort}" },
                },
            },
        };

        return JsonSerializer.Serialize(policy, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Generates a Tailscale Serve TCP passthrough config forwarding ONLY <paramref name="meshPort"/> as raw mTLS ciphertext
    /// directly to the target OS resource's Kestrel mTLS listener (never terminating TLS in the sidecar).
    /// </summary>
    public static string BuildTcpPassthroughServeConfig(string upstreamHost, int meshPort = UserspaceTailscaleSidecarResource.DefaultMeshPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(upstreamHost);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);

        var serve = new
        {
            TCP = new Dictionary<string, object>
            {
                [meshPort.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new { TCPForward = $"{upstreamHost}:{meshPort}" },
            },
        };

        return JsonSerializer.Serialize(serve, new JsonSerializerOptions { WriteIndented = true });
    }
}

public static class HeadscaleHostingExtensions
{
    public static IResourceBuilder<HeadscaleResource> AddHeadscale(
        this IDistributedApplicationBuilder builder,
        string name = "headscale",
        int? hostControlPort = null,
        int meshPort = UserspaceTailscaleSidecarResource.DefaultMeshPort,
        string imageTag = HeadscaleResource.DefaultTag)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var configDir = Path.Combine(Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..")), ".intochat-os", "headscale", name);
        Directory.CreateDirectory(configDir);

        var aclPath = Path.Combine(configDir, "acl-policy.hujson");
        File.WriteAllText(aclPath, HeadscalePolicyBuilder.BuildDefaultDenyMeshPolicy(meshPort));

        var configYamlPath = Path.Combine(configDir, "config.yaml");
        File.WriteAllText(configYamlPath, BuildMinimalHeadscaleConfig(HeadscaleResource.ControlPort, HeadscaleResource.MetricsPort));

        var resource = new HeadscaleResource(name);
        return builder.AddResource(resource)
            .WithImage(HeadscaleResource.DefaultImage, imageTag)
            .WithArgs("serve")
            .WithHttpEndpoint(port: hostControlPort, targetPort: HeadscaleResource.ControlPort, name: HeadscaleResource.HttpEndpointName)
            .WithVolume($"{name}-data", "/var/lib/headscale")
            .WithBindMount(configDir, "/etc/headscale", isReadOnly: true);
    }

    public static IResourceBuilder<TResource> WithUserspaceTailscaleSidecar<TResource>(
        this IResourceBuilder<TResource> target,
        IResourceBuilder<HeadscaleResource> headscale,
        IResourceBuilder<ParameterResource> preAuthKey,
        int meshPort = UserspaceTailscaleSidecarResource.DefaultMeshPort,
        int socks5Port = UserspaceTailscaleSidecarResource.DefaultSocks5Port,
        string imageTag = UserspaceTailscaleSidecarResource.DefaultTag)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(headscale);
        ArgumentNullException.ThrowIfNull(preAuthKey);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(socks5Port, 0);

        var sidecarName = $"{target.Resource.Name}-tailscale";
        var configDir = Path.Combine(
            Path.GetFullPath(Path.Combine(target.ApplicationBuilder.AppHostDirectory, "..", "..")),
            ".intochat-os",
            "tailscale",
            sidecarName);
        Directory.CreateDirectory(configDir);

        var serveConfigPath = Path.Combine(configDir, "serve-mesh.json");
        File.WriteAllText(serveConfigPath, HeadscalePolicyBuilder.BuildTcpPassthroughServeConfig(target.Resource.Name, meshPort));

        var socks5ServerAddr = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"127.0.0.1:{socks5Port}");
        var socks5Uri = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"socks5://127.0.0.1:{socks5Port}");
        var sidecar = new UserspaceTailscaleSidecarResource(sidecarName);
        target.ApplicationBuilder.AddResource(sidecar)
            .WithImage(UserspaceTailscaleSidecarResource.DefaultImage, imageTag)
            .WithEnvironment("TS_USERSPACE", "true")
            .WithEnvironment("TS_STATE_DIR", "/var/lib/tailscale")
            .WithEnvironment("TS_SOCKS5_SERVER", socks5ServerAddr)
            .WithEnvironment("TS_SERVE_CONFIG", "/etc/tailscale/serve-mesh.json")
            .WithEnvironment("TS_AUTHKEY", preAuthKey)
            .WithEnvironment(ctx =>
            {
                var controlUrl = headscale.Resource.ControlEndpoint.IsAllocated
                    ? headscale.Resource.ControlEndpoint.Url
                    : $"http://{headscale.Resource.Name}:{HeadscaleResource.ControlPort}";
                ctx.EnvironmentVariables["TS_EXTRA_ARGS"] = $"--login-server={controlUrl} --advertise-tags=tag:intochat-peer --hostname={target.Resource.Name}";
            })
            .WithVolume($"{sidecarName}-state", "/var/lib/tailscale")
            .WithBindMount(configDir, "/etc/tailscale", isReadOnly: true)
            .WaitFor(headscale);

        var section = ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName);
        var enabledEnv = ModuleConfiguration.EnvironmentName($"{section}:Enabled");
        var portEnv = ModuleConfiguration.EnvironmentName($"{section}:MeshPort");
        var socksEnv = ModuleConfiguration.EnvironmentName($"{section}:Socks5ProxyUri");

        return target
            .WithEnvironment(enabledEnv, "true")
            .WithEnvironment(portEnv, meshPort.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithEnvironment(socksEnv, socks5Uri);
    }

    private static string BuildMinimalHeadscaleConfig(int controlPort, int metricsPort) =>
        $"""
        server_url: http://headscale:{controlPort}
        listen_addr: 0.0.0.0:{controlPort}
        metrics_listen_addr: 127.0.0.1:{metricsPort}
        noise:
          private_key_path: /var/lib/headscale/noise_private.key
        prefixes:
          v4: 100.64.0.0/10
          v6: fd7a:115c:a1e0::/48
        derp:
          server:
            enabled: false
          urls:
            - https://controlplane.tailscale.com/derpmap/default
        database:
          type: sqlite
          sqlite:
            path: /var/lib/headscale/db.sqlite
        policy:
          mode: file
          path: /etc/headscale/acl-policy.hujson
        dns:
          magic_dns: true
          base_domain: mesh.intochat.internal
        """.ReplaceLineEndings("\n") + "\n";
}

public sealed class MeshModuleHosting : ModuleHosting<MeshModule>
{
    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
    }
}
