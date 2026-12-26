using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Identity.Mesh;

public static class PinnedPeerCertificateTools
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    public static X509Certificate2 CreateSelfSignedPeerCertificate(
        ECDsa peerKey, string peerId, DateTimeOffset nowUtc, TimeSpan lifetime,
        IReadOnlyList<System.Net.IPAddress>? extraSanIps = null, IReadOnlyList<string>? extraSanDnsNames = null)
    {
        ArgumentNullException.ThrowIfNull(peerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(peerKey.ExportSubjectPublicKeyInfo());
        var request = BuildCertificateRequest(peerKey, peerId, extraSanIps, extraSanDnsNames);
        using var ephemeral = request.CreateSelfSigned(nowUtc.AddMinutes(-5), nowUtc.Add(lifetime));
        var pfxBytes = ephemeral.Export(X509ContentType.Pfx);
        try { return X509CertificateLoader.LoadPkcs12(pfxBytes, password: null, X509KeyStorageFlags.Exportable); }
        finally { CryptographicOperations.ZeroMemory(pfxBytes); }
    }

    private static CertificateRequest BuildCertificateRequest(
        ECDsa peerKey, string peerId, IReadOnlyList<System.Net.IPAddress>? extraSanIps, IReadOnlyList<string>? extraSanDnsNames)
    {
        var request = new CertificateRequest(new X500DistinguishedName($"CN={SanitizeCommonName(peerId)}"), peerKey, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyAgreement, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid), new Oid(ClientAuthOid)], critical: false));
        request.CertificateExtensions.Add(BuildSanExtension(extraSanIps, extraSanDnsNames));
        return request;
    }

    private static X509Extension BuildSanExtension(IReadOnlyList<System.Net.IPAddress>? extraSanIps, IReadOnlyList<string>? extraSanDnsNames)
    {
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddDnsName("mesh.local");
        foreach (var dns in extraSanDnsNames ?? []) { if (!string.IsNullOrWhiteSpace(dns)) { san.AddDnsName(dns.Trim()); } }
        san.AddIpAddress(System.Net.IPAddress.Loopback);
        san.AddIpAddress(System.Net.IPAddress.IPv6Loopback);
        foreach (var ip in extraSanIps ?? [])
        {
            if (ip is not null && !ip.Equals(System.Net.IPAddress.Loopback) && !ip.Equals(System.Net.IPAddress.IPv6Loopback)) { san.AddIpAddress(ip); }
        }
        return san.Build();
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
