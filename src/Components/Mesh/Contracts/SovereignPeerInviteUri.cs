using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Invocation;
using QRCoder;

namespace IntoChat.Mesh;

public sealed record SovereignPeerCard(
    string BrainId,
    string DisplayName,
    string PeerSigningSpkiBase64,
    string WireGuardCurve25519PublicKeyBase64,
    string[] EndpointHints,
    string? RosenpassClassicMcEliecePubKeyHash = null,
    DateTimeOffset IssuedAtUtc = default,
    string SignatureBase64 = "");

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SovereignPeerCard))]
internal sealed partial class SovereignPeerCardJsonContext : JsonSerializerContext;

/// <summary>
/// Air-gapped / QR-code Sovereign peer pairing URI (<c>intochat://peer/v1?&lt;base64url&gt;</c>):
/// self-authenticates the peer's <see cref="BrainId"/>, NIST P-256 mTLS signing SPKI, Curve25519 WireGuard public key,
/// endpoint hints, and optional Rosenpass post-quantum public-key digest under the peer's NIST P-256 ECDSA signature
/// so two Sovereign OS machines pair directly with zero cloud rendezvous server.
/// </summary>
public static class SovereignPeerInviteUri
{
    public const string SchemePrefix = "intochat://peer/v1?";
    private const string SignatureDomain = "intochat-sovereign-peer-card-v1\n";

    public static string Encode(SovereignPeerCard card, ECDsa ownerSigningKey)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        if (!BrainId.IsValid(card.BrainId))
        {
            throw new ArgumentException("SovereignPeerCard.BrainId is invalid.", nameof(card));
        }

        var spki = ownerSigningKey.ExportSubjectPublicKeyInfo();
        BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
        var expectedSpkiBase64 = Convert.ToBase64String(spki);
        if (!string.IsNullOrWhiteSpace(card.PeerSigningSpkiBase64)
            && !string.Equals(card.PeerSigningSpkiBase64, expectedSpkiBase64, StringComparison.Ordinal))
        {
            throw new CryptographicException("SovereignPeerCard.PeerSigningSpkiBase64 does not match the provided owner signing key.");
        }

        var wgPub = Convert.FromBase64String(card.WireGuardCurve25519PublicKeyBase64);
        if (wgPub.Length != 32)
        {
            throw new ArgumentException("WireGuard Curve25519 public key must decode to 32 bytes.", nameof(card));
        }

        var normalized = card with
        {
            PeerSigningSpkiBase64 = expectedSpkiBase64,
            EndpointHints = card.EndpointHints ?? [],
            IssuedAtUtc = card.IssuedAtUtc == default ? DateTimeOffset.UtcNow : card.IssuedAtUtc,
        };

        var canonical = BuildCanonicalBytes(normalized);
        var sig = ownerSigningKey.SignData(canonical, HashAlgorithmName.SHA256);
        var signedCard = normalized with { SignatureBase64 = Convert.ToBase64String(sig) };

        var json = JsonSerializer.SerializeToUtf8Bytes(signedCard, SovereignPeerCardJsonContext.Default.SovereignPeerCard);
        return SchemePrefix + Base64UrlEncode(json);
    }

    public static SovereignPeerCard DecodeAndVerify(string inviteUri)
    {
        if (string.IsNullOrWhiteSpace(inviteUri)
            || !inviteUri.StartsWith(SchemePrefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("Sovereign peer invite URI must start with 'intochat://peer/v1?'.");
        }

        var encoded = inviteUri[SchemePrefix.Length..].Trim();
        if (encoded.Length is 0 or > 16384)
        {
            throw new CryptographicException("Sovereign peer invite URI payload length is invalid.");
        }

        SovereignPeerCard? card;
        byte[] spki;
        byte[] wgPub;
        byte[] sig;
        try
        {
            var json = Base64UrlDecode(encoded);
            card = JsonSerializer.Deserialize(json, SovereignPeerCardJsonContext.Default.SovereignPeerCard);
            if (card is null
                || !BrainId.IsValid(card.BrainId)
                || string.IsNullOrWhiteSpace(card.PeerSigningSpkiBase64)
                || string.IsNullOrWhiteSpace(card.WireGuardCurve25519PublicKeyBase64)
                || string.IsNullOrWhiteSpace(card.SignatureBase64))
            {
                throw new CryptographicException("Malformed SovereignPeerCard payload.");
            }

            spki = Convert.FromBase64String(card.PeerSigningSpkiBase64);
            wgPub = Convert.FromBase64String(card.WireGuardCurve25519PublicKeyBase64);
            sig = Convert.FromBase64String(card.SignatureBase64);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new CryptographicException("Malformed SovereignPeerCard encoding.", ex);
        }

        if (wgPub.Length != 32)
        {
            throw new CryptographicException("WireGuard Curve25519 public key in SovereignPeerCard is not 32 bytes.");
        }

        BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(spki, out _);

        var canonical = BuildCanonicalBytes(card);
        if (!ecdsa.VerifyData(canonical, sig, HashAlgorithmName.SHA256))
        {
            throw new CryptographicException("SovereignPeerCard P-256 signature verification failed.");
        }

        return card;
    }

    public static bool TryDecodeAndVerify(string? inviteUri, out SovereignPeerCard? card)
    {
        try
        {
            card = DecodeAndVerify(inviteUri ?? string.Empty);
            return true;
        }
        catch (CryptographicException)
        {
            card = null;
            return false;
        }
    }

    public static string RenderQrSvg(string inviteUri, int pixelsPerModule = 6)
    {
        _ = DecodeAndVerify(inviteUri);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(inviteUri, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data);
        return svg.GetGraphic(Math.Clamp(pixelsPerModule, 2, 20));
    }

    private static byte[] BuildCanonicalBytes(SovereignPeerCard card)
    {
        var sb = new StringBuilder(256);
        sb.Append(SignatureDomain);
        sb.Append(card.BrainId).Append('\n');
        sb.Append(card.DisplayName ?? string.Empty).Append('\n');
        sb.Append(card.PeerSigningSpkiBase64).Append('\n');
        sb.Append(card.WireGuardCurve25519PublicKeyBase64).Append('\n');
        sb.Append(card.RosenpassClassicMcEliecePubKeyHash ?? string.Empty).Append('\n');
        sb.Append(card.IssuedAtUtc.ToUnixTimeMilliseconds()).Append('\n');
        foreach (var hint in card.EndpointHints ?? [])
        {
            sb.Append(hint).Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        var mod = padded.Length % 4;
        if (mod == 2) { padded += "=="; }
        else if (mod == 3) { padded += "="; }
        else if (mod == 1) { throw new FormatException("Invalid base64url length."); }
        return Convert.FromBase64String(padded);
    }
}
