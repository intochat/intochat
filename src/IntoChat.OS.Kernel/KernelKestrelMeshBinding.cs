using System.Globalization;
using System.Net;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace IntoChat.OS.Kernel;

internal static partial class KernelKestrelBinding
{
    public static void ConfigureMeshMtlsKestrelIfEnabled(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (KernelHost.IsGeneratingOpenApi())
        {
            return;
        }

        var sectionName = ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName);
        var meshOpts = ResolveMeshOptions(builder, sectionName);
        if (meshOpts is not { Enabled: true })
        {
            return;
        }

        meshOpts.Validate();
        var bindIp = !string.IsNullOrWhiteSpace(meshOpts.BindAddress) ? IPAddress.Parse(meshOpts.BindAddress.Trim()) : IPAddress.Loopback;
        PropagateMeshConfig(builder, sectionName, meshOpts.MeshPort, bindIp);
        ListenMeshKestrel(builder, meshOpts.MeshPort, meshOpts.Tls13Only, bindIp);
    }

    private static MeshOptions? ResolveMeshOptions(WebApplicationBuilder builder, string sectionName)
    {
        var section = builder.Configuration.GetSection(sectionName);
        var isCandidate = builder.Configuration.GetValue<bool>("IntoChatOS:Candidate");
        var instanceName = builder.Configuration["IntoChatOS:Kernel:Instance"];
        var meshOpts = section.Get<MeshOptions>();
        if (section["Enabled"] is null)
        {
            return MeshOptions.ResolveDesktopAware(meshOpts, builder.Configuration[IntoChatOSNames.TopologyKey], instanceName, isCandidate);
        }

        if (meshOpts is { Enabled: true } && section["MeshPort"] is null)
        {
            var replicaOffset = MeshOptions.ResolveClusterReplicaOffset(instanceName);
            if (replicaOffset > 0)
            {
                meshOpts.MeshPort += replicaOffset;
            }
        }

        return meshOpts;
    }

    private static void PropagateMeshConfig(WebApplicationBuilder builder, string sectionName, int meshPort, IPAddress bindIp)
        => _ = builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{sectionName}:Enabled"] = "true",
            [$"{sectionName}:MeshPort"] = meshPort.ToString(CultureInfo.InvariantCulture),
            [$"{sectionName}:BindAddress"] = bindIp.ToString(),
        });

    private static void ListenMeshKestrel(WebApplicationBuilder builder, int meshPort, bool tls13Only, IPAddress bindIp)
        => _ = builder.WebHost.ConfigureKestrel((context, kestrel) =>
        {
            var sp = kestrel.ApplicationServices;
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            kestrel.ConfigureMeshMtlsEndpoint(meshPort, trust.EnsureLocalCertificate, validator, bindIp, tls13Only);
            BindConfiguredPrimaryKestrelEndpoints(context.Configuration, kestrel, meshPort);
        });

    private static void BindConfiguredPrimaryKestrelEndpoints(IConfiguration configuration, KestrelServerOptions kestrel, int meshPort)
    {
        var configuredUrls = configuration["urls"] ?? configuration["ASPNETCORE_URLS"];
        if (!string.IsNullOrWhiteSpace(configuredUrls))
        {
            foreach (var rawUrl in configuredUrls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                BindSingleUrl(rawUrl, kestrel, meshPort);
            }

            return;
        }

        BindPortList(configuration["http_ports"] ?? configuration["ASPNETCORE_HTTP_PORTS"], kestrel, meshPort, isHttps: false);
        BindPortList(configuration["https_ports"] ?? configuration["ASPNETCORE_HTTPS_PORTS"], kestrel, meshPort, isHttps: true);
    }

    private static void BindSingleUrl(string rawUrl, KestrelServerOptions kestrel, int meshPort)
    {
        if (!TryParseBindingAddress(rawUrl, out var address))
        {
            return;
        }

        var isHttps = string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(address.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if ((!isHttp && !isHttps) || address.Port == meshPort)
        {
            return;
        }

        Action<ListenOptions> configureListen = isHttps ? static l => _ = l.UseHttps() : static _ => { };
        var host = address.Host.Trim();
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            kestrel.ListenLocalhost(address.Port, configureListen);
        }
        else if (IPAddress.TryParse(host.Trim('[', ']'), out var parsedIp))
        {
            kestrel.Listen(parsedIp, address.Port, configureListen);
        }
        else
        {
            kestrel.ListenAnyIP(address.Port, configureListen);
        }
    }

    private static bool TryParseBindingAddress(string rawUrl, out BindingAddress address)
    {
        try
        {
            address = BindingAddress.Parse(rawUrl);
            return true;
        }
        catch (FormatException)
        {
            address = null!;
            return false;
        }
    }

    private static void BindPortList(string? rawPorts, KestrelServerOptions kestrel, int meshPort, bool isHttps)
    {
        if (string.IsNullOrWhiteSpace(rawPorts))
        {
            return;
        }

        Action<ListenOptions> configureListen = isHttps ? static l => _ = l.UseHttps() : static _ => { };
        foreach (var token in rawPorts.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port is > 0 and <= 65535
                && port != meshPort)
            {
                kestrel.ListenAnyIP(port, configureListen);
            }
        }
    }
}
