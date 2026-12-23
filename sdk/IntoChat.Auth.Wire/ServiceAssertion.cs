using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace IntoChat.Capabilities.Identity;

public interface IServiceAssertionSigner
{
    bool IsConfigured { get; }

    Uri? ServiceUri { get; }

    string Sign(string brainId, string purpose, string method, string pathAndQuery, ReadOnlySpan<byte> body);
}

public sealed record ServiceAssertionClaims(
    string Issuer,
    string Audience,
    string Operation,
    string Request,
    string Jti,
    DateTimeOffset ExpiresAt,
    string? Subject = null,
    string? Purpose = null);

public static partial class ServiceAssertion
{
    public const string Scheme = "Service";

    public const string Type = "service";

    public const int LifetimeSeconds = 60;

    public const int MaxTokenLength = 4096;

    public static string Request(string method, string pathAndQuery, ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentNullException.ThrowIfNull(pathAndQuery);
        var text = method.ToUpperInvariant() + "\n" + pathAndQuery + "\n" + Convert.ToHexStringLower(SHA256.HashData(body));
        return CompactJws.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static string Sign(ServiceAssertionClaims claims, ECDsa privateKey, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(privateKey);
        ArgumentNullException.ThrowIfNull(clock);
        if (!Valid(claims, clock.GetUtcNow()))
        { throw new ArgumentException("An assertion needs an operation, a request binding and a lifetime of at most 60 seconds.", nameof(claims)); }
        return CompactJws.Sign(
            JsonSerializer.SerializeToUtf8Bytes(new ServiceAssertionHeader("ES256", Type, claims.Issuer), ServiceAssertionJsonContext.Default.ServiceAssertionHeader),
            JsonSerializer.SerializeToUtf8Bytes(new ServiceAssertionPayload(claims.Issuer, claims.Audience, claims.ExpiresAt.ToUnixTimeSeconds(), claims.Jti,
                claims.Operation, claims.Request, claims.Subject, claims.Purpose), ServiceAssertionJsonContext.Default.ServiceAssertionPayload),
            privateKey);
    }

    public static ServiceAssertionClaims? Verify(string? token, Func<string, (ECDsa Key, string Audience)?> keyOf, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(keyOf);
        ArgumentNullException.ThrowIfNull(clock);
        if (CompactJws.Split(token, MaxTokenLength) is not { } parts) { return null; }
        try
        {
            var header = JsonSerializer.Deserialize(CompactJws.Decode(parts[0]), ServiceAssertionJsonContext.Default.ServiceAssertionHeader);
            if (header is not { Alg: "ES256", Typ: Type } || string.IsNullOrEmpty(header.Kid)) { return null; }
            if (keyOf(header.Kid) is not { } trusted) { return null; }
            if (!CompactJws.SignatureHolds(parts, trusted.Key)) { return null; }
            var payload = JsonSerializer.Deserialize(CompactJws.Decode(parts[1]), ServiceAssertionJsonContext.Default.ServiceAssertionPayload);
            if (payload is null || payload.Iss != header.Kid || payload.Aud is not { } audience || audience != trusted.Audience ||
                payload.Exp is < 0 or > 253_402_300_799) { return null; }
            var claims = new ServiceAssertionClaims(header.Kid, audience, payload.Op ?? "", payload.Req ?? "", payload.Jti ?? "",
                DateTimeOffset.FromUnixTimeSeconds(payload.Exp), payload.Sub, payload.Purpose);
            return Valid(claims, clock.GetUtcNow()) ? claims : null;
        }
        catch (FormatException) { return null; }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; }
        catch (CryptographicException) { return null; }
    }

    private static bool Valid(ServiceAssertionClaims claims, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(claims.Issuer) && claims.Issuer.Length <= 100 &&
        !string.IsNullOrWhiteSpace(claims.Audience) && claims.Audience.Length <= 500 &&
        claims.Operation is { Length: > 0 } && OperationName().IsMatch(claims.Operation) &&
        claims.Request is { Length: 43 } &&
        !string.IsNullOrWhiteSpace(claims.Jti) && claims.Jti.Length <= 128 &&
        claims.ExpiresAt > now && claims.ExpiresAt <= now.AddSeconds(LifetimeSeconds) &&
        (claims.Subject is null || (!string.IsNullOrWhiteSpace(claims.Subject) && claims.Subject.Length <= 200)) &&
        (claims.Purpose is null || (claims.Purpose is { Length: > 0 } && OperationName().IsMatch(claims.Purpose)));

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,99}$")]
    private static partial Regex OperationName();
}

internal sealed record ServiceAssertionHeader(string? Alg, string? Typ, string? Kid);

internal sealed record ServiceAssertionPayload(
    string? Iss,
    string? Aud,
    long Exp,
    string? Jti,
    string? Op,
    string? Req,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sub = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ServiceAssertionHeader))]
[JsonSerializable(typeof(ServiceAssertionPayload))]
internal sealed partial class ServiceAssertionJsonContext : JsonSerializerContext;
