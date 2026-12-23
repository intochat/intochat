using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Wire;

public enum SoftwareCategory
{
    System = 0,
    App = 1,
    KnowledgePack = 2,
    Skill = 3,
    Storage = 4,
    Network = 5,
    Toolchain = 6,
}

public enum SoftwareDeliveryKind
{
    BuiltIn = 0,
    NativeBinary = 1,
    WasiModule = 2,
    WebBundle = 3,
    KnowledgeData = 4,
    ToolchainArchive = 5,
}

public sealed record SoftwareAllowanceClaims(
    string Issuer,
    string AccountId,
    string OrganisationId,
    string Tier,
    bool ClosedOrgMode,
    IReadOnlyList<string> AllowedSoftwarePatterns,
    IReadOnlyList<string> RevokedSoftwareVersions,
    string Jti,
    DateTimeOffset ExpiresAt)
{
    public bool Allows(string softwareFullName, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareFullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var versioned = $"{softwareFullName}@{version}";
        for (var i = 0; i < RevokedSoftwareVersions.Count; i++)
        {
            if (string.Equals(RevokedSoftwareVersions[i], versioned, StringComparison.OrdinalIgnoreCase)
                || string.Equals(RevokedSoftwareVersions[i], softwareFullName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        for (var i = 0; i < AllowedSoftwarePatterns.Count; i++)
        {
            if (MatchesPattern(AllowedSoftwarePatterns[i], softwareFullName))
            {
                return true;
            }
        }

        return !ClosedOrgMode && softwareFullName.StartsWith("intochat/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesPattern(string pattern, string softwareFullName)
    {
        if (string.IsNullOrWhiteSpace(pattern)) { return false; }
        var trimmed = pattern.Trim();
        if (trimmed == "*") { return true; }
        if (trimmed.EndsWith("/*", StringComparison.Ordinal))
        {
            var ownerPrefix = trimmed[..^1];
            return softwareFullName.StartsWith(ownerPrefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(trimmed, softwareFullName, StringComparison.OrdinalIgnoreCase);
    }
}

public static class SoftwareAllowanceToken
{
    public const string TokenType = "ic-allowance+jwt";
    public const int MaxLifetimeSeconds = 86_400 * 7;
    public const int MaxTokenLength = 16_384;

    public static string Sign(SoftwareAllowanceClaims claims, ECDsa privateKey, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(clock);

        var now = clock.GetUtcNow();
        if (!IsValid(claims, now))
        {
            throw new ArgumentException("Invalid SoftwareAllowanceClaims or lifetime exceeds 7 days.", nameof(claims));
        }

        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(
            new AllowanceJwsHeader("ES256", TokenType, claims.Issuer),
            SoftwareWireJsonContext.Default.AllowanceJwsHeader);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            new AllowanceJwsPayload(
                claims.Issuer,
                claims.AccountId,
                claims.OrganisationId,
                claims.Tier,
                claims.ClosedOrgMode,
                [.. claims.AllowedSoftwarePatterns],
                [.. claims.RevokedSoftwareVersions],
                claims.Jti,
                claims.ExpiresAt.ToUnixTimeSeconds()),
            SoftwareWireJsonContext.Default.AllowanceJwsPayload);

        var body = $"{Base64Url.EncodeToString(headerBytes)}.{Base64Url.EncodeToString(payloadBytes)}";
        var sig = privateKey.SignData(Encoding.ASCII.GetBytes(body), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{body}.{Base64Url.EncodeToString(sig)}";
    }

    public static SoftwareAllowanceClaims? Verify(string? token, Func<string, ECDsa?> resolveKey, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(resolveKey);
        ArgumentNullException.ThrowIfNull(clock);
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength) { return null; }

        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0].Length == 0 || parts[1].Length == 0 || parts[2].Length == 0) { return null; }

        try
        {
            var header = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[0]), SoftwareWireJsonContext.Default.AllowanceJwsHeader);
            if (header is not { Alg: "ES256", Typ: TokenType } || string.IsNullOrWhiteSpace(header.Kid)) { return null; }
            if (resolveKey(header.Kid) is not { } key) { return null; }

            var sig = Base64Url.DecodeFromChars(parts[2]);
            if (sig.Length != 64 || !key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                return null;
            }

            var payload = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(parts[1]), SoftwareWireJsonContext.Default.AllowanceJwsPayload);
            if (payload is null || payload.Iss != header.Kid || payload.Exp is <= 0 or > 253_402_300_799) { return null; }

            var claims = new SoftwareAllowanceClaims(
                header.Kid,
                payload.Sub ?? string.Empty,
                payload.Org ?? string.Empty,
                payload.Tier ?? "free",
                payload.ClosedOrg,
                payload.Allow ?? [],
                payload.Revoke ?? [],
                payload.Jti ?? string.Empty,
                DateTimeOffset.FromUnixTimeSeconds(payload.Exp));

            return IsValid(claims, clock.GetUtcNow()) ? claims : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException or CryptographicException)
        {
            return null;
        }
    }

    private static bool IsValid(SoftwareAllowanceClaims claims, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(claims.Issuer) && claims.Issuer.Length <= 100 &&
        !string.IsNullOrWhiteSpace(claims.AccountId) && claims.AccountId.Length <= 128 &&
        !string.IsNullOrWhiteSpace(claims.OrganisationId) && claims.OrganisationId.Length <= 128 &&
        !string.IsNullOrWhiteSpace(claims.Tier) && claims.Tier.Length <= 32 &&
        !string.IsNullOrWhiteSpace(claims.Jti) && claims.Jti.Length <= 128 &&
        claims.ExpiresAt > now && claims.ExpiresAt <= now.AddSeconds(MaxLifetimeSeconds);
}

public sealed record SoftwareReleaseEnvelope(
    string Owner,
    string Name,
    string Version,
    SoftwareCategory Category,
    SoftwareDeliveryKind Delivery,
    string MerkleRootCid,
    string? DownloadUrl = null,
    long SizeBytes = 0,
    string? SignerKeyId = null,
    string? SignatureBase64Url = null)
{
    public string FullName => $"{Owner}/{Name}";

    public byte[] CanonicalPayloadBytes()
        => Encoding.UTF8.GetBytes($"intochat-software-release-v1\n{Owner}/{Name}@{Version}\ncategory={Category}\ndelivery={Delivery}\ncid={MerkleRootCid}\nsize={SizeBytes}\n");

    public SoftwareReleaseEnvelope SignWithP256(string keyId, ECDsa privateKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        ArgumentNullException.ThrowIfNull(privateKey);
        var sig = privateKey.SignData(CanonicalPayloadBytes(), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return this with { SignerKeyId = keyId, SignatureBase64Url = Base64Url.EncodeToString(sig) };
    }

    public bool VerifyWithP256(Func<string, ECDsa?> resolvePublicKey)
    {
        ArgumentNullException.ThrowIfNull(resolvePublicKey);
        if (string.IsNullOrWhiteSpace(SignerKeyId) || string.IsNullOrWhiteSpace(SignatureBase64Url)) { return false; }
        if (resolvePublicKey(SignerKeyId) is not { } key) { return false; }
        try
        {
            var sig = Base64Url.DecodeFromChars(SignatureBase64Url);
            return sig.Length == 64 && key.VerifyData(CanonicalPayloadBytes(), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return false;
        }
    }
}

public sealed record CloudSoftwareCatalogResponse(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<SoftwareReleaseEnvelope> Releases,
    IReadOnlyList<string> RevokedVersions);

internal sealed record AllowanceJwsHeader(string? Alg, string? Typ, string? Kid);

internal sealed record AllowanceJwsPayload(
    string? Iss,
    string? Sub,
    string? Org,
    string? Tier,
    bool ClosedOrg,
    string[]? Allow,
    string[]? Revoke,
    string? Jti,
    long Exp);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AllowanceJwsHeader))]
[JsonSerializable(typeof(AllowanceJwsPayload))]
[JsonSerializable(typeof(SoftwareReleaseEnvelope))]
[JsonSerializable(typeof(CloudSoftwareCatalogResponse))]
internal sealed partial class SoftwareWireJsonContext : JsonSerializerContext;
