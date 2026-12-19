using System.Net;
using System.Net.Sockets;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Modules.Configuration;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Kernel;

public sealed class KernelHostMeshAndHttpsEndpointsFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ResolveDesktopAware_OffsetsMultiReplicaClusterPortsAndSkipsCandidate()
    {
        var replicaA = MeshOptions.ResolveDesktopAware(null, IntoChatOSNames.TopologyLocal, "os-a", isCandidate: false);
        var replicaB = MeshOptions.ResolveDesktopAware(null, IntoChatOSNames.TopologyLocal, "os-b", isCandidate: false);
        var replicaC = MeshOptions.ResolveDesktopAware(null, IntoChatOSNames.TopologyLocal, "OperatingSystem-c", isCandidate: false);
        var candidate = MeshOptions.ResolveDesktopAware(null, IntoChatOSNames.TopologyLocal, "kernel-candidate", isCandidate: true);

        Assert.True(replicaA.Enabled);
        Assert.Equal(7443, replicaA.MeshPort);

        Assert.True(replicaB.Enabled);
        Assert.Equal(7444, replicaB.MeshPort);

        Assert.True(replicaC.Enabled);
        Assert.Equal(7445, replicaC.MeshPort);

        Assert.False(candidate.Enabled);
    }

    [Fact]
    public async Task ConfigureMeshMtlsKestrelIfEnabled_PreservesBothHttpAndHttpsUrlsAcrossTwoLocalReplicas()
    {
        var (baseMeshPort, httpA, httpsA, httpB, httpsB) = ReserveDistinctPorts();

        await using var appA = BuildMinimalMeshKernelApp("os-a", baseMeshPort, httpA, httpsA);
        await using var appB = BuildMinimalMeshKernelApp("os-b", baseMeshPort, httpB, httpsB);

        try
        {
            await appA.StartAsync(Ct);
            await appB.StartAsync(Ct);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Ports: mesh={baseMeshPort}/{baseMeshPort + 1}, httpA={httpA}, httpsA={httpsA}, httpB={httpB}, httpsB={httpsB}",
                ex);
        }

        try
        {
            var meshSection = ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName);
            Assert.Equal(baseMeshPort.ToString(System.Globalization.CultureInfo.InvariantCulture), appA.Configuration[$"{meshSection}:MeshPort"]);
            Assert.Equal((baseMeshPort + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), appB.Configuration[$"{meshSection}:MeshPort"]);

            using var insecureHandler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            };
            using var client = new HttpClient(insecureHandler);

            Assert.Equal("ok-os-a", await client.GetStringAsync($"http://127.0.0.1:{httpA}/ready", Ct));
            Assert.Equal("ok-os-a", await client.GetStringAsync($"https://localhost:{httpsA}/ready", Ct));
            Assert.Equal("ok-os-b", await client.GetStringAsync($"http://127.0.0.1:{httpB}/ready", Ct));
            Assert.Equal("ok-os-b", await client.GetStringAsync($"https://localhost:{httpsB}/ready", Ct));
        }
        finally
        {
            await appB.StopAsync(CancellationToken.None);
            await appA.StopAsync(CancellationToken.None);
        }
    }

    private static WebApplication BuildMinimalMeshKernelApp(string instanceName, int baseMeshPort, int httpPort, int httpsPort)
    {
        var meshSection = ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
            ["IntoChatOS:Kernel:Instance"] = instanceName,
            [$"{meshSection}:Enabled"] = "true",
            [$"{meshSection}:BindAddress"] = "127.0.0.1",
            ["ASPNETCORE_URLS"] = $"https://localhost:{httpsPort};http://localhost:{httpPort}",
        });

        // Override default 7443 base port via post-configure options while leaving raw MeshPort unset to exercise replica offset.
        var trust = new DynamicMeshTrustStore();
        builder.Services.AddSingleton(trust);
        builder.Services.AddSingleton(new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki));

        // Seed base port only if replica A, otherwise let ResolveClusterReplicaOffset add +1 from baseMeshPort:
        var offset = MeshOptions.ResolveClusterReplicaOffset(instanceName);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{meshSection}:MeshPort"] = (baseMeshPort + offset).ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

        KernelHost.ConfigureMeshMtlsKestrelIfEnabled(builder);

        var app = builder.Build();
        app.MapGet("/ready", () => $"ok-{instanceName}");
        return app;
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static (int BaseMeshPort, int HttpA, int HttpsA, int HttpB, int HttpsB) ReserveDistinctPorts()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var mesh0 = ReservePort();
            TcpListener? l0 = null;
            TcpListener? l1 = null;
            TcpListener? l2 = null;
            TcpListener? l3 = null;
            TcpListener? l4 = null;
            TcpListener? l5 = null;
            try
            {
                l0 = new TcpListener(IPAddress.Loopback, mesh0);
                l0.Start();
                l1 = new TcpListener(IPAddress.Loopback, mesh0 + 1);
                l1.Start();
                l2 = new TcpListener(IPAddress.Loopback, 0);
                l2.Start();
                l3 = new TcpListener(IPAddress.Loopback, 0);
                l3.Start();
                l4 = new TcpListener(IPAddress.Loopback, 0);
                l4.Start();
                l5 = new TcpListener(IPAddress.Loopback, 0);
                l5.Start();
                return (
                    mesh0,
                    ((IPEndPoint)l2.LocalEndpoint).Port,
                    ((IPEndPoint)l3.LocalEndpoint).Port,
                    ((IPEndPoint)l4.LocalEndpoint).Port,
                    ((IPEndPoint)l5.LocalEndpoint).Port);
            }
            catch (SocketException)
            {
            }
            finally
            {
                l5?.Stop();
                l4?.Stop();
                l3?.Stop();
                l2?.Stop();
                l1?.Stop();
                l0?.Stop();
            }
        }

        throw new InvalidOperationException("Could not reserve distinct loopback ports.");
    }
}
