using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Mesh.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.Mesh;

public sealed class HeadscaleAspireHostingFacts
{
    [Fact]
    public void DefaultDenyAclPolicyPermitsOnlyMeshPort7443BetweenTaggedPeers()
    {
        var json = HeadscalePolicyBuilder.BuildDefaultDenyMeshPolicy(7443);
        Assert.Contains("\"tag:intochat-peer:7443\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain(":22", json, StringComparison.Ordinal);
        Assert.DoesNotContain(":*", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserspaceTailscaleSidecarConfiguresUserspaceModeLoopbackSocks5AndMeshPortPassthrough()
    {
        var builder = DistributedApplication.CreateBuilder([]);
        var headscale = builder.AddHeadscale("headscale-ctrl", meshPort: 7443);
        var authKey = builder.AddParameter("ts-preauth-key", secret: true);
        var peer = builder.AddContainer("friend-os", "ghcr.io/intochat/os", "latest")
            .WithEndpoint(targetPort: 7443, name: "mesh", scheme: "https")
            .WithUserspaceTailscaleSidecar(headscale, authKey, meshPort: 7443, socks5Port: 1055);

        using var app = builder.Build();
        var model = app.Services.GetRequiredService<DistributedApplicationModel>();

        var headscaleResource = Assert.Single(model.Resources.OfType<HeadscaleResource>());
        Assert.Equal("headscale-ctrl", headscaleResource.Name);

        var sidecar = Assert.Single(model.Resources.OfType<UserspaceTailscaleSidecarResource>());
        Assert.Equal("friend-os-tailscale", sidecar.Name);

        // Sidecar must never expose host endpoints or privileged container runtime args.
        Assert.False(sidecar.TryGetEndpoints(out _));
        Assert.False(sidecar.Annotations.OfType<ContainerRuntimeArgsCallbackAnnotation>().Any());

        var sidecarEnv = await ResolveEnvironmentAsync(sidecar);
        Assert.Equal("true", sidecarEnv["TS_USERSPACE"]);
        Assert.Equal("127.0.0.1:1055", sidecarEnv["TS_SOCKS5_SERVER"]);
        Assert.Equal("/etc/tailscale/serve-mesh.json", sidecarEnv["TS_SERVE_CONFIG"]);
        Assert.Contains("--advertise-tags=tag:intochat-peer", sidecarEnv["TS_EXTRA_ARGS"]?.ToString() ?? string.Empty, StringComparison.Ordinal);

        var peerEnv = await ResolveEnvironmentAsync(peer.Resource);
        Assert.Equal("true", peerEnv["IntoChatOS__Modules__mesh__Options__Enabled"]);
        Assert.Equal("7443", peerEnv["IntoChatOS__Modules__mesh__Options__MeshPort"]);
        Assert.Equal("socks5://127.0.0.1:1055", peerEnv["IntoChatOS__Modules__mesh__Options__Socks5ProxyUri"]);
    }

    private static async Task<Dictionary<string, object>> ResolveEnvironmentAsync(IResource resource)
    {
        var env = new Dictionary<string, object>(StringComparer.Ordinal);
        var context = new EnvironmentCallbackContext(new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish), env);
        if (resource.TryGetEnvironmentVariables(out var callbacks))
        {
            foreach (var callback in callbacks)
            {
                await callback.Callback(context);
            }
        }

        return env;
    }
}
