using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DigitalBrain.Capabilities.Identity;

public sealed record GuestTicketClaims(string Issuer, string Audience, string Session, string Jti, DateTimeOffset ExpiresAt, DateTimeOffset Until);

public static partial class GuestTicket
{
    public const string Type = "guest";

    public const int LifetimeSeconds = 60;

    public const int MaxTokenLength = 4096;

    public static readonly TimeSpan LongestStay = TimeSpan.FromHours(24);

    public static string Sign(GuestTicketClaims claims, ECDsa privateKey, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(clock);
        if (!Valid(claims, clock.GetUtcNow()))
        { throw new ArgumentException("A guest ticket needs a session, a lifetime of at most 60 seconds and a stay of at most 24 hours.", nameof(claims)); }
        return CompactJws.Sign(
            JsonSerializer.SerializeToUtf8Bytes(new GuestTicketHeader("ES256", Type, claims.Issuer), GuestTicketJsonContext.Default.GuestTicketHeader),
            JsonSerializer.SerializeToUtf8Bytes(new GuestTicketPayload(claims.Issuer, claims.Audience, claims.ExpiresAt.ToUnixTimeSeconds(), claims.Jti,
                claims.Session, claims.Until.ToUnixTimeSeconds()), GuestTicketJsonContext.Default.GuestTicketPayload),
            privateKey);
    }

    public static GuestTicketClaims? Verify(string? token, Func<string, (ECDsa Key, string Audience)?> keyOf, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(keyOf);
        ArgumentNullException.ThrowIfNull(clock);
        if (CompactJws.Split(token, MaxTokenLength) is not { } parts) { return null; }
        try
        {
            var header = JsonSerializer.Deserialize(CompactJws.Decode(parts[0]), GuestTicketJsonContext.Default.GuestTicketHeader);
            if (header is not { Alg: "ES256", Typ: Type } || string.IsNullOrEmpty(header.Kid)) { return null; }
            if (keyOf(header.Kid) is not { } trusted) { return null; }
            if (!CompactJws.SignatureHolds(parts, trusted.Key)) { return null; }
            var payload = JsonSerializer.Deserialize(CompactJws.Decode(parts[1]), GuestTicketJsonContext.Default.GuestTicketPayload);
            if (payload is null || payload.Iss != header.Kid || payload.Aud is not { } audience || audience != trusted.Audience ||
                payload.Exp is < 0 or > 253_402_300_799 || payload.Until is < 0 or > 253_402_300_799) { return null; }
            var claims = new GuestTicketClaims(header.Kid, audience, payload.Sid ?? "", payload.Jti ?? "",
                DateTimeOffset.FromUnixTimeSeconds(payload.Exp), DateTimeOffset.FromUnixTimeSeconds(payload.Until));
            return Valid(claims, clock.GetUtcNow()) ? claims : null;
        }
        catch (FormatException) { return null; }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; }
        catch (CryptographicException) { return null; }
    }

    private static bool Valid(GuestTicketClaims claims, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(claims.Issuer) && claims.Issuer.Length <= 100 &&
        !string.IsNullOrWhiteSpace(claims.Audience) && claims.Audience.Length <= 500 &&
        claims.Session is { Length: > 0 } && SessionName().IsMatch(claims.Session) &&
        !string.IsNullOrWhiteSpace(claims.Jti) && claims.Jti.Length <= 128 &&
        claims.ExpiresAt > now && claims.ExpiresAt <= now.AddSeconds(LifetimeSeconds) &&
        claims.Until > now && claims.Until <= now.Add(LongestStay);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex SessionName();
}

internal sealed record GuestTicketHeader(string? Alg, string? Typ, string? Kid);

internal sealed record GuestTicketPayload(string? Iss, string? Aud, long Exp, string? Jti, string? Sid, long Until);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GuestTicketHeader))]
[JsonSerializable(typeof(GuestTicketPayload))]
internal sealed partial class GuestTicketJsonContext : JsonSerializerContext;
