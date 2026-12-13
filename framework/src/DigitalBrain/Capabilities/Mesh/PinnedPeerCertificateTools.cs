using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DigitalBrain.Invocation;

namespace DigitalBrain.Capabilities.Mesh;

/// <summary>
/// Zero-CA-trust X.509 mTLS certificate generation and NIST P-256 SPKI public-key pinning for Mesh peers.
/// Public Certificate Authorities are ignored completely: a peer certificate is accepted if and only if
/// its SubjectPublicKeyInfo is a valid NIST P-256 key pinned in the local trust set and within its validity window.
/// </summary>
public static class PinnedPeerCertificateTools
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    public static X509Certificate2 CreateSelfSignedPeerCertificate(
        ECDsa peerKey,
        string peerId,
        DateTimeOffset nowUtc,
        TimeSpan lifetime,
        IReadOnlyList<System.Net.IPAddress>? extraSanIps = null,
        IReadOnlyList<string>? extraSanDnsNames = null)
    {
        ArgumentNullException.ThrowIfNull(peerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);

        var spki = peerKey.ExportSubjectPublicKeyInfo();
        BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);

        var subject = new X500DistinguishedName($"CN={SanitizeCommonName(peerId)}");
        var request = new CertificateRequest(subject, peerKey, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyAgreement,
            critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(ServerAuthOid), new Oid(ClientAuthOid)],
            critical: false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddDnsName("mesh.local");
        if (extraSanDnsNames is not null)
        {
            foreach (var dns in extraSanDnsNames)
            {
                if (!string.IsNullOrWhiteSpace(dns))
                {
                    sanBuilder.AddDnsName(dns.Trim());
                }
            }
        }

        sanBuilder.AddIpAddress(System.Net.IPAddress.Loopback);
        sanBuilder.AddIpAddress(System.Net.IPAddress.IPv6Loopback);
        if (extraSanIps is not null)
        {
            foreach (var ip in extraSanIps)
            {
                if (ip is not null && !ip.Equals(System.Net.IPAddress.Loopback) && !ip.Equals(System.Net.IPAddress.IPv6Loopback))
                {
                    sanBuilder.AddIpAddress(ip);
                }
            }
        }

        request.CertificateExtensions.Add(sanBuilder.Build());

        using var ephemeral = request.CreateSelfSigned(nowUtc.AddMinutes(-5), nowUtc.Add(lifetime));
        // Re-import via PKCS#12 so Windows SChannel can access the private key during TLS 1.3/1.2 handshakes.
        var pfxBytes = ephemeral.Export(X509ContentType.Pfx);
        try
        {
            return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null, X509KeyStorageFlags.Exportable);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfxBytes);
        }
    }

    public static byte[] ExtractVerifiedP256Spki(X509Certificate2? certificate, DateTimeOffset nowUtc)
    {
        if (certificate is null)
        {
            return [];
        }

        var notBefore = new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
        var notAfter = new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        if (nowUtc < notBefore || nowUtc > notAfter)
        {
            return [];
        }

        try
        {
            var spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
            BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
            return spki;
        }
        catch (CryptographicException)
        {
            return [];
        }
    }

    private static string SanitizeCommonName(string value)
    {
        var chars = value.Where(static c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray();
        return chars.Length == 0 ? "mesh-peer" : new string(chars);
    }
}

/// <summary>
/// Thread-safe pinned peer SPKI verifier for both Kestrel inbound mTLS and <see cref="DigitalBrain.Capabilities.Http.Egress"/> outbound mTLS.
/// </summary>
public sealed class PinnedPeerCertificateValidator
{
    private readonly TimeProvider _clock;
    private readonly Func<ReadOnlyMemory<byte>, bool> _isTrustedSpki;

    public PinnedPeerCertificateValidator(
        Func<ReadOnlyMemory<byte>, bool> isTrustedSpki,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(isTrustedSpki);
        _isTrustedSpki = isTrustedSpki;
        _clock = clock ?? TimeProvider.System;
    }

    public static PinnedPeerCertificateValidator FromPinnedSpkis(
        IEnumerable<byte[]> pinnedSpkis,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(pinnedSpkis);
        var snapshots = pinnedSpkis.Select(static k => (byte[])k.Clone()).ToArray();
        foreach (var key in snapshots)
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(key);
        }

        return new PinnedPeerCertificateValidator(
            candidate => snapshots.Any(pinned => CryptographicOperations.FixedTimeEquals(candidate.Span, pinned)),
            clock);
    }

    public bool Validate(X509Certificate2? certificate)
    {
        var spki = PinnedPeerCertificateTools.ExtractVerifiedP256Spki(certificate, _clock.GetUtcNow());
        return spki.Length > 0 && _isTrustedSpki(spki);
    }
}
