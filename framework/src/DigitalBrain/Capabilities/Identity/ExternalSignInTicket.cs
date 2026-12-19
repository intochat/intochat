using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Capabilities.Identity;

public sealed record ExternalSignInClaims(string Issuer, string Audience, string Email, string Name, bool EmailVerified,
    string Amr, string Jti, DateTimeOffset ExpiresAt, string? Picture = null);

public static class ExternalSignInTicket
{
    public const int LifetimeSeconds = 60;
    public const int MaxTokenLength = 4096;
    public const int MaxPictureLength = 500;
    private const string P256Oid = "1.2.840.10045.3.1.7";
    private static readonly string[] Methods = ["pwd", "google", "otp", "api"];

    public static ECDsa ImportPublicKey(string spkiBase64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spkiBase64);
        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spkiBase64), out _);
            if (key.ExportParameters(false).Curve.Oid.Value != P256Oid) { throw new CryptographicException("The key is not a P-256 key."); }
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public static string Sign(ExternalSignInClaims claims, ECDsa privateKey, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(clock);
        if (!Valid(claims, clock.GetUtcNow()))
        { throw new ArgumentException("A ticket needs a verified address, a known method and a lifetime of at most 60 seconds.", nameof(claims)); }
        return CompactJws.Sign(
            JsonSerializer.SerializeToUtf8Bytes(new ExternalSignInHeader("ES256", "JWT", claims.Issuer), ExternalSignInTicketJsonContext.Default.ExternalSignInHeader),
            JsonSerializer.SerializeToUtf8Bytes(new ExternalSignInPayload(claims.Issuer, claims.Audience, claims.ExpiresAt.ToUnixTimeSeconds(),
                claims.Jti, claims.Email, claims.Name, claims.EmailVerified, claims.Amr, NormalizePictureUrl(claims.Picture)), ExternalSignInTicketJsonContext.Default.ExternalSignInPayload),
            privateKey);
    }

    public static ExternalSignInClaims? Verify(string? token, Func<string, (ECDsa Key, string Audience)?> keyOf, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(keyOf);
        ArgumentNullException.ThrowIfNull(clock);
        if (CompactJws.Split(token, MaxTokenLength) is not { } parts) { return null; }
        try
        {
            var header = JsonSerializer.Deserialize(CompactJws.Decode(parts[0]), ExternalSignInTicketJsonContext.Default.ExternalSignInHeader);
            if (header is not { Alg: "ES256" } || header.Typ is not (null or "JWT") || string.IsNullOrEmpty(header.Kid)) { return null; }
            if (keyOf(header.Kid) is not { } trusted) { return null; }
            if (!CompactJws.SignatureHolds(parts, trusted.Key)) { return null; }
            var payload = JsonSerializer.Deserialize(CompactJws.Decode(parts[1]), ExternalSignInTicketJsonContext.Default.ExternalSignInPayload);
            if (payload is null || payload.Iss != header.Kid || payload.Aud is not { } audience || audience != trusted.Audience ||
                payload.Exp is < 0 or > 253_402_300_799) { return null; }
            var picture = payload.Picture is { Length: > 0 } rawPic ? NormalizePictureUrl(rawPic) : null;
            if (payload.Picture is { Length: > 0 } && picture is null) { return null; }
            var claims = new ExternalSignInClaims(header.Kid, audience, payload.Email ?? "", payload.Name ?? "", payload.EmailVerified,
                payload.Amr ?? "", payload.Jti ?? "", DateTimeOffset.FromUnixTimeSeconds(payload.Exp), picture);
            return Valid(claims, clock.GetUtcNow()) ? claims : null;
        }
        catch (FormatException) { return null; }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; }
        catch (CryptographicException) { return null; }
    }

    public static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) { return null; }
        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length > 255 || normalized.Any(char.IsControl)) { return null; }
        var at = normalized.IndexOf('@');
        return at <= 0 || at == normalized.Length - 1 || normalized.IndexOf('@', at + 1) >= 0 ? null : normalized;
    }

    public static string? NormalizePictureUrl(string? picture)
    {
        if (string.IsNullOrWhiteSpace(picture)) { return null; }
        var trimmed = picture.Trim();
        if (trimmed.Length > MaxPictureLength || trimmed.Any(char.IsControl)) { return null; }
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? trimmed
            : null;
    }

    private static bool Valid(ExternalSignInClaims claims, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(claims.Issuer) && claims.Issuer.Length <= 100 &&
        !string.IsNullOrWhiteSpace(claims.Audience) && claims.Audience.Length <= 500 &&
        claims.EmailVerified && Methods.Contains(claims.Amr, StringComparer.Ordinal) &&
        NormalizeEmail(claims.Email) is not null &&
        !string.IsNullOrWhiteSpace(claims.Jti) && claims.Jti.Length <= 128 &&
        claims.Name is { Length: <= 200 } &&
        (claims.Picture is null || NormalizePictureUrl(claims.Picture) is not null) &&
        claims.ExpiresAt > now && claims.ExpiresAt <= now.AddSeconds(LifetimeSeconds);

}

internal sealed record ExternalSignInHeader(string? Alg, string? Typ, string? Kid);

internal sealed record ExternalSignInPayload(string? Iss, string? Aud, long Exp, string? Jti, string? Email, string? Name,
    [property: JsonPropertyName("email_verified")] bool EmailVerified, string? Amr,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Picture = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ExternalSignInHeader))]
[JsonSerializable(typeof(ExternalSignInPayload))]
internal sealed partial class ExternalSignInTicketJsonContext : JsonSerializerContext;
