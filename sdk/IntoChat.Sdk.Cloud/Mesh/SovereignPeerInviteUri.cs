using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using QRCoder;

namespace IntoChat.Sdk.Cloud.Mesh;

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

public static class SovereignPeerInviteUri
{
    public const string SchemePrefix = "intochat://peer/v1?";
    private const string SignatureDomain = "intochat-sovereign-peer-card-v1\n";

    public static string Encode(SovereignPeerCard card, ECDsa ownerSigningKey, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        var expectedSpkiBase64 = ValidateAndResolveSpki(card, ownerSigningKey);
        var normalized = card with
        {
            PeerSigningSpkiBase64 = expectedSpkiBase64,
            EndpointHints = card.EndpointHints ?? [],
            IssuedAtUtc = card.IssuedAtUtc == default ? (clock ?? TimeProvider.System).GetUtcNow() : card.IssuedAtUtc,
        };

        var sig = ownerSigningKey.SignData(BuildCanonicalBytes(normalized), HashAlgorithmName.SHA256);
        var signedCard = normalized with { SignatureBase64 = Convert.ToBase64String(sig) };
        var json = JsonSerializer.SerializeToUtf8Bytes(signedCard, SovereignPeerCardJsonContext.Default.SovereignPeerCard);
        return SchemePrefix + Base64Url.EncodeToString(json);
    }

    private static string ValidateAndResolveSpki(SovereignPeerCard card, ECDsa ownerSigningKey)
    {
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

        if (Convert.FromBase64String(card.WireGuardCurve25519PublicKeyBase64).Length != 32)
        {
            throw new ArgumentException("WireGuard Curve25519 public key must decode to 32 bytes.", nameof(card));
        }

        return expectedSpkiBase64;
    }

    public static SovereignPeerCard DecodeAndVerify(string inviteUri)
    {
        var (card, spki, wgPub, sig) = ParseAndDecodeCard(inviteUri);
        if (wgPub.Length != 32)
        {
            throw new CryptographicException("WireGuard Curve25519 public key in SovereignPeerCard is not 32 bytes.");
        }

        BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
        if (!ecdsa.VerifyData(BuildCanonicalBytes(card), sig, HashAlgorithmName.SHA256))
        {
            throw new CryptographicException("SovereignPeerCard P-256 signature verification failed.");
        }

        return card;
    }

    private static (SovereignPeerCard Card, byte[] Spki, byte[] WgPub, byte[] Sig) ParseAndDecodeCard(string inviteUri)
    {
        if (string.IsNullOrWhiteSpace(inviteUri) || !inviteUri.StartsWith(SchemePrefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("Sovereign peer invite URI must start with 'intochat://peer/v1?'.");
        }

        var encoded = inviteUri[SchemePrefix.Length..].Trim();
        if (encoded.Length is 0 or > 16384)
        {
            throw new CryptographicException("Sovereign peer invite URI payload length is invalid.");
        }

        try
        {
            var json = Base64Url.DecodeFromChars(encoded);
            var card = JsonSerializer.Deserialize(json, SovereignPeerCardJsonContext.Default.SovereignPeerCard);
            if (card is null || !BrainId.IsValid(card.BrainId) || string.IsNullOrWhiteSpace(card.PeerSigningSpkiBase64)
                || string.IsNullOrWhiteSpace(card.WireGuardCurve25519PublicKeyBase64) || string.IsNullOrWhiteSpace(card.SignatureBase64))
            {
                throw new CryptographicException("Malformed SovereignPeerCard payload.");
            }

            return (card, Convert.FromBase64String(card.PeerSigningSpkiBase64), Convert.FromBase64String(card.WireGuardCurve25519PublicKeyBase64), Convert.FromBase64String(card.SignatureBase64));
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new CryptographicException("Malformed SovereignPeerCard encoding.", ex);
        }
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
        return new SvgQRCode(data).GetGraphic(Math.Clamp(pixelsPerModule, 2, 20));
    }

    private static byte[] BuildCanonicalBytes(SovereignPeerCard card)
    {
        var sb = new StringBuilder(256);
        _ = sb.Append(SignatureDomain)
            .Append(card.BrainId).Append('\n')
            .Append(card.DisplayName ?? string.Empty).Append('\n')
            .Append(card.PeerSigningSpkiBase64).Append('\n')
            .Append(card.WireGuardCurve25519PublicKeyBase64).Append('\n')
            .Append(card.RosenpassClassicMcEliecePubKeyHash ?? string.Empty).Append('\n')
            .Append(card.IssuedAtUtc.ToUnixTimeMilliseconds()).Append('\n');
        foreach (var hint in card.EndpointHints ?? [])
        {
            _ = sb.Append(hint).Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
