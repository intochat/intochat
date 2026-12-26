using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using IntoChat.Capabilities.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace IntoChat.Host.Mesh;

public static class MeshKestrelExtensions
{
    public const int DefaultMeshPort = 7443;

    public static KestrelServerOptions ConfigureMeshMtlsEndpoint(
        this KestrelServerOptions kestrel,
        int meshPort,
        Func<X509Certificate2> serverCertificateSelector,
        PinnedPeerCertificateValidator clientCertificateValidator,
        IPAddress? meshBindAddress = null,
        bool tls13Only = true)
    {
        ArgumentNullException.ThrowIfNull(kestrel);
        ArgumentNullException.ThrowIfNull(serverCertificateSelector);
        ArgumentNullException.ThrowIfNull(clientCertificateValidator);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(meshPort, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(meshPort, 65535);

        kestrel.Listen(meshBindAddress ?? IPAddress.Loopback, meshPort, listenOptions =>
        {
            listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
            listenOptions.UseHttps(new HttpsConnectionAdapterOptions
            {
                ServerCertificateSelector = (_, _) => serverCertificateSelector(),
                SslProtocols = tls13Only ? SslProtocols.Tls13 : (SslProtocols.Tls13 | SslProtocols.Tls12),
                ClientCertificateMode = ClientCertificateMode.RequireCertificate,
                CheckCertificateRevocation = false,
                ClientCertificateValidation = (certificate, _, _) => clientCertificateValidator.Validate(certificate),
            });
        });
        return kestrel;
    }

    public static KestrelServerOptions ConfigureIsolatedMeshEndpoints(
        this KestrelServerOptions kestrel,
        int ownerLoopbackPort,
        int meshPort,
        X509Certificate2 meshServerCertificate,
        PinnedPeerCertificateValidator clientCertificateValidator,
        IPAddress? meshBindAddress = null,
        bool tls13Only = true)
    {
        ArgumentNullException.ThrowIfNull(kestrel);
        ArgumentNullException.ThrowIfNull(meshServerCertificate);
        ArgumentNullException.ThrowIfNull(clientCertificateValidator);
        if (!meshServerCertificate.HasPrivateKey) { throw new ArgumentException("Mesh server certificate must carry a private key.", nameof(meshServerCertificate)); }
        if (ownerLoopbackPort > 0 && ownerLoopbackPort == meshPort) { throw new ArgumentException("Owner loopback port and Mesh mTLS port must be distinct.", nameof(meshPort)); }
        if (ownerLoopbackPort >= 0) { kestrel.Listen(IPAddress.Loopback, ownerLoopbackPort); }
        return kestrel.ConfigureMeshMtlsEndpoint(meshPort, () => meshServerCertificate, clientCertificateValidator, meshBindAddress, tls13Only);
    }
}
