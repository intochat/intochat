using System.Net.Quic;

namespace IntoChat.Mesh.Domain;

public enum MeshTransportKind
{
    QuicDirect,
    Tls13Mtls,
    BlindRelay
}

public sealed record MeshTransportCapabilities(
    bool LocalQuicSupported,
    bool RemoteQuicSupported,
    bool DirectReachable,
    bool RelayAvailable,
    int DefaultMtlsPort = QuicMeshTransport.DefaultMeshPort,
    int DefaultQuicPort = QuicMeshTransport.DefaultMeshPort);

public sealed record NegotiatedMeshEndpoint(
    MeshTransportKind TransportKind,
    string Host,
    int Port,
    string AlpnProtocol,
    bool UsedFallback,
    string Reason);

public sealed class QuicMeshTransport(Func<bool>? quicSupportProbe = null)
{
    public const int DefaultMeshPort = 7443;
    public const string QuicAlpnProtocol = "intochat-mesh-quic/1";
    public const string Tls13AlpnProtocol = "intochat-mesh-mtls/1";

    private readonly Func<bool> _quicSupportProbe = quicSupportProbe ?? (() => QuicConnection.IsSupported);

    public bool IsQuicSupported => _quicSupportProbe();

    public MeshTransportCapabilities ProbeCapabilities(
        bool remoteQuicSupported,
        bool directReachable,
        bool relayAvailable = true,
        int mtlsPort = DefaultMeshPort,
        int quicPort = DefaultMeshPort)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(mtlsPort, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(quicPort, 0);
        return new MeshTransportCapabilities(
            IsQuicSupported,
            remoteQuicSupported,
            directReachable,
            relayAvailable,
            mtlsPort,
            quicPort);
    }

    public NegotiatedMeshEndpoint NegotiateEndpoint(
        string directHost,
        MeshTransportCapabilities capabilities,
        string? relayHost = null,
        int relayPort = DefaultMeshPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directHost);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(relayPort, 0);

        if (capabilities.DirectReachable && capabilities.LocalQuicSupported && capabilities.RemoteQuicSupported)
        {
            return new(MeshTransportKind.QuicDirect, directHost, capabilities.DefaultQuicPort, QuicAlpnProtocol, false, "quic-negotiated");
        }

        if (capabilities.DirectReachable)
        {
            var reason = capabilities.LocalQuicSupported ? "remote-quic-unsupported" : "local-quic-unsupported";
            return new(MeshTransportKind.Tls13Mtls, directHost, capabilities.DefaultMtlsPort, Tls13AlpnProtocol, true, reason);
        }

        if (capabilities.RelayAvailable && !string.IsNullOrWhiteSpace(relayHost))
        {
            return new(MeshTransportKind.BlindRelay, relayHost, relayPort, Tls13AlpnProtocol, true, "direct-unreachable-relay-fallback");
        }

        throw new InvalidOperationException("No reachable mesh transport path available.");
    }

    public NegotiatedMeshEndpoint NegotiateWithLiveFallback(
        string directHost,
        bool remoteQuicSupported,
        bool directReachable,
        bool quicHandshakeSucceeded,
        string? relayHost = null,
        int relayPort = DefaultMeshPort)
    {
        var capabilities = ProbeCapabilities(
            remoteQuicSupported,
            directReachable,
            !string.IsNullOrWhiteSpace(relayHost));
        var negotiated = NegotiateEndpoint(directHost, capabilities, relayHost, relayPort);
        if (negotiated.TransportKind == MeshTransportKind.QuicDirect && !quicHandshakeSucceeded)
        {
            return new NegotiatedMeshEndpoint(
                MeshTransportKind.Tls13Mtls,
                directHost,
                capabilities.DefaultMtlsPort,
                Tls13AlpnProtocol,
                true,
                "quic-handshake-failed-mtls-fallback");
        }

        return negotiated;
    }
}
