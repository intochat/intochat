using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Identity;
using Microsoft.AspNetCore.Http;

namespace DigitalBrain.Runtime.Http.Webhooks;

public interface IPublicIngress
{
    Uri? BaseUrl { get; }
    event Action<Uri?>? Changed;
}

public static partial class WebhookRoutes
{
    public const string Prefix = "/hooks";
    public const string ForwardOperation = "webhooks.forward";

    public static bool IsSegment(string? segment) => segment is { Length: > 0 and <= 128 } && SegmentPattern().IsMatch(segment);

    public static string For(string connector, string hook)
    {
        if (!IsSegment(connector)) { throw new ArgumentException("A connector is 1-128 characters of [A-Za-z0-9_-].", nameof(connector)); }
        if (!IsSegment(hook)) { throw new ArgumentException("A hook is 1-128 characters of [A-Za-z0-9_-].", nameof(hook)); }
        return $"{Prefix}/{connector}/{hook}";
    }

    public static Uri UrlFor(Uri baseUrl, string connector, string hook)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (baseUrl.IsAbsoluteUri && baseUrl.AbsolutePath != "/")
        {
            throw new ArgumentException("A hooks base URL is an origin; hooks live at its root.", nameof(baseUrl));
        }
        return new Uri(AudienceOf(baseUrl) + For(connector, hook));
    }

    public static string AudienceOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri) { throw new ArgumentException("A hook URL is absolute.", nameof(url)); }
        return url.GetLeftPart(UriPartial.Authority);
    }

    public static string NewHook() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex SegmentPattern();
}

public sealed record WebhookScheme(string Connector, string SignatureHeader, string? SignaturePrefix, string DeliveryIdHeader, string EventHeader)
{
    public static WebhookScheme GitHub { get; } = new("github", "X-Hub-Signature-256", "sha256=", "X-GitHub-Delivery", "X-GitHub-Event");
    public static WebhookScheme Linear { get; } = new("linear", "Linear-Signature", null, "Linear-Delivery", "Linear-Event");
    public static TimeSpan LinearFreshness { get; } = TimeSpan.FromSeconds(60);
}

public static class WebhookSignature
{
    public static bool Holds(WebhookScheme scheme, string? header, ReadOnlySpan<byte> body, ReadOnlySpan<byte> secret)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var prefix = scheme.SignaturePrefix ?? "";
        if (secret.IsEmpty || header is null || header.Length != prefix.Length + 64 || !header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }
        byte[] supplied;
        try { supplied = Convert.FromHexString(header.AsSpan(prefix.Length)); }
        catch (FormatException) { return false; }
        return CryptographicOperations.FixedTimeEquals(supplied, HMACSHA256.HashData(secret, body));
    }

    public static string Sign(WebhookScheme scheme, ReadOnlySpan<byte> body, ReadOnlySpan<byte> secret)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        return (scheme.SignaturePrefix ?? "") + Convert.ToHexStringLower(HMACSHA256.HashData(secret, body));
    }

    public static byte[] SecretBytes(string secret) => Encoding.UTF8.GetBytes(secret ?? throw new ArgumentNullException(nameof(secret)));
}

public enum WebhookAdmission
{
    Refused = 0,
    ServiceSigned = 1,
    Forwarded = 2,
}

public readonly record struct WebhookDecision(WebhookAdmission Admission, string? AssertionId = null, string? Issuer = null, DateTimeOffset? ExpiresAt = null)
{
    public bool Admitted => Admission != WebhookAdmission.Refused;
}

public static class WebhookGate
{
    public static WebhookDecision Admit(
        WebhookScheme scheme,
        Func<string, string?> header,
        ReadOnlySpan<byte> body,
        string path,
        ReadOnlySpan<byte> connectionSecret,
        string brain,
        Func<string, (ECDsa Key, string Audience)?> servicesOf,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentNullException.ThrowIfNull(servicesOf);
        ArgumentNullException.ThrowIfNull(clock);

        if (header("Authorization") is { } authorization && authorization.StartsWith(ServiceAssertion.Scheme + " ", StringComparison.OrdinalIgnoreCase))
        {
            var claims = ServiceAssertion.Verify(authorization[(ServiceAssertion.Scheme.Length + 1)..], servicesOf, clock);
            var valid = claims is not null && string.Equals(claims.Operation, WebhookRoutes.ForwardOperation, StringComparison.Ordinal)
                && string.Equals(claims.Subject, brain, StringComparison.Ordinal) && string.Equals(claims.Request, ServiceAssertion.Request("POST", path, body), StringComparison.Ordinal);
            return valid ? new WebhookDecision(WebhookAdmission.Forwarded, claims!.Jti, claims.Issuer, claims.ExpiresAt) : new WebhookDecision(WebhookAdmission.Refused);
        }
        return WebhookSignature.Holds(scheme, header(scheme.SignatureHeader), body, connectionSecret)
            ? new WebhookDecision(WebhookAdmission.ServiceSigned)
            : new WebhookDecision(WebhookAdmission.Refused);
    }

    public static WebhookDecision Admit(
        WebhookScheme scheme,
        IHeaderDictionary headers,
        ReadOnlySpan<byte> body,
        string path,
        ReadOnlySpan<byte> connectionSecret,
        string brain,
        Func<string, (ECDsa Key, string Audience)?> servicesOf,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(scheme);
        if (headers.TryGetValue("Authorization", out var authorizations) && authorizations.Count > 1
            || headers.TryGetValue(scheme.SignatureHeader, out var signatures) && signatures.Count > 1)
        {
            return new WebhookDecision(WebhookAdmission.Refused);
        }
        return Admit(scheme, name => headers.TryGetValue(name, out var values) && values.Count == 1 ? values[0] : null,
            body, path, connectionSecret, brain, servicesOf, clock);
    }
}
