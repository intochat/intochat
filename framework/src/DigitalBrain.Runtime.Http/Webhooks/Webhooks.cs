using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Identity;
using Microsoft.AspNetCore.Http;

namespace DigitalBrain.Runtime.Http.Webhooks;

/// <summary>
/// The public base URL webhooks reach this host at: configuration on a hosted install, an injected value in development, or a
/// tunnel in front of a desktop. It changes when a tunnel restarts, and connectors register their hook URLs again then.
/// </summary>
public interface IPublicIngress
{
    /// <summary>The current public base URL, or null while there is none.</summary>
    Uri? BaseUrl { get; }

    /// <summary>Raised with the new base URL (or null) whenever it changes.</summary>
    event Action<Uri?>? Changed;
}

/// <summary>The one route every webhook reaches: <c>POST /hooks/{connector}/{hook}</c>, where the hook is an opaque per-connection id.</summary>
public static partial class WebhookRoutes
{
    /// <summary>The prefix of every webhook route; a hooks listener serves nothing else.</summary>
    public const string Prefix = "/hooks";

    /// <summary>The service-assertion operation of a delivery a trusted issuer forwards unchanged.</summary>
    public const string ForwardOperation = "webhooks.forward";

    /// <summary>Whether <paramref name="segment"/> is a valid connector or hook segment: 1-128 characters of <c>[A-Za-z0-9_-]</c>.</summary>
    public static bool IsSegment(string? segment) => segment is { Length: > 0 and <= 128 } && SegmentPattern().IsMatch(segment);

    /// <summary>The path a connection's hook answers at.</summary>
    public static string For(string connector, string hook)
    {
        if (!IsSegment(connector)) { throw new ArgumentException("A connector is 1-128 characters of [A-Za-z0-9_-].", nameof(connector)); }
        if (!IsSegment(hook)) { throw new ArgumentException("A hook is 1-128 characters of [A-Za-z0-9_-].", nameof(hook)); }
        return $"{Prefix}/{connector}/{hook}";
    }

    /// <summary>
    /// The public URL of a connection's hook: <paramref name="baseUrl"/>'s origin and <see cref="For"/>. Hooks live at the origin's
    /// root, so a base URL with a path is refused; a forwarder and the gate then agree on the audience and the bound path.
    /// </summary>
    public static Uri UrlFor(Uri baseUrl, string connector, string hook)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (baseUrl.IsAbsoluteUri && baseUrl.AbsolutePath != "/")
        {
            throw new ArgumentException("A hooks base URL is an origin; hooks live at its root.", nameof(baseUrl));
        }

        return new Uri(AudienceOf(baseUrl) + For(connector, hook));
    }

    /// <summary>The audience a forwarded delivery to <paramref name="url"/> is signed for: its origin, <c>scheme://host[:port]</c>, no trailing slash.</summary>
    public static string AudienceOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri) { throw new ArgumentException("A hook URL is absolute.", nameof(url)); }
        return url.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>A new opaque hook id: 16 random bytes, lower-case hex. It names nothing internal.</summary>
    public static string NewHook() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>A new per-connection webhook secret: 32 random bytes, lower-case hex.</summary>
    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex SegmentPattern();
}

/// <summary>How one service signs its webhook deliveries: the header carrying the hex HMAC-SHA256 (after an optional prefix), and the delivery id and event headers.</summary>
public sealed record WebhookScheme(string Connector, string SignatureHeader, string? SignaturePrefix, string DeliveryIdHeader, string EventHeader)
{
    /// <summary>GitHub: <c>X-Hub-Signature-256: sha256=&lt;hex&gt;</c>, <c>X-GitHub-Delivery</c>, <c>X-GitHub-Event</c>.</summary>
    public static WebhookScheme GitHub { get; } = new("github", "X-Hub-Signature-256", "sha256=", "X-GitHub-Delivery", "X-GitHub-Event");

    /// <summary>
    /// Linear: <c>Linear-Signature: &lt;hex&gt;</c>, <c>Linear-Delivery</c>, <c>Linear-Event</c>. Linear also stamps the body with
    /// <c>webhookTimestamp</c> (unix milliseconds); the caller refuses a delivery older than <see cref="LinearFreshness"/>, since
    /// the signature alone does not stop a replay.
    /// </summary>
    public static WebhookScheme Linear { get; } = new("linear", "Linear-Signature", null, "Linear-Delivery", "Linear-Event");

    /// <summary>How old a Linear delivery's <c>webhookTimestamp</c> may be.</summary>
    public static TimeSpan LinearFreshness { get; } = TimeSpan.FromSeconds(60);
}

/// <summary>The one HMAC check for webhook deliveries: the signature header is the scheme's prefix and the lower-case hex HMAC-SHA256 of the raw body under the secret, compared in constant time.</summary>
public static class WebhookSignature
{
    /// <summary>Whether <paramref name="header"/> signs <paramref name="body"/> under <paramref name="secret"/> in <paramref name="scheme"/>.</summary>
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

    /// <summary>The signature header value of <paramref name="body"/> under <paramref name="secret"/> (tests, fakes and forwarders that sign).</summary>
    public static string Sign(WebhookScheme scheme, ReadOnlySpan<byte> body, ReadOnlySpan<byte> secret)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        return (scheme.SignaturePrefix ?? "") + Convert.ToHexStringLower(HMACSHA256.HashData(secret, body));
    }

    /// <summary>The bytes of a text secret as the services that issue them use it: its UTF-8 encoding.</summary>
    public static byte[] SecretBytes(string secret) => Encoding.UTF8.GetBytes(secret ?? throw new ArgumentNullException(nameof(secret)));
}

/// <summary>How a delivery was let in, if it was.</summary>
public enum WebhookAdmission
{
    /// <summary>Refused: neither the service's signature nor a forwarding assertion holds.</summary>
    Refused = 0,

    /// <summary>The service signed it with the connection's own secret.</summary>
    ServiceSigned = 1,

    /// <summary>A trusted issuer forwarded the original delivery to this brain under <see cref="WebhookRoutes.ForwardOperation"/>.</summary>
    Forwarded = 2,
}

/// <summary>
/// The gate's decision: how the delivery was let in, and for a forwarded one the assertion's id, issuer and expiry, which the caller
/// records against replay until the assertion expires.
/// </summary>
public readonly record struct WebhookDecision(WebhookAdmission Admission, string? AssertionId = null, string? Issuer = null, DateTimeOffset? ExpiresAt = null)
{
    /// <summary>Whether the delivery was let in.</summary>
    public bool Admitted => Admission != WebhookAdmission.Refused;
}

/// <summary>
/// The admission decision of the webhook route, pure for tests. A delivery is let in when the scheme's signature header verifies
/// with the connection's own secret, or when <c>Authorization: Service &lt;jwt&gt;</c> is a service assertion from a trusted issuer
/// for <see cref="WebhookRoutes.ForwardOperation"/>, bound to POST, this path and query and this exact body, with this brain as its
/// subject; <c>servicesOf</c> answers each trusted issuer's key with the audience <see cref="WebhookRoutes.AudienceOf"/>
/// of the current public base URL. A request carrying a Service authorization (the scheme matched case-insensitively) is decided
/// on it alone, never on a signature header. Replay is the caller's: dedupe by the delivery id, for a forwarded delivery also by
/// <see cref="WebhookDecision.AssertionId"/>, and for a scheme with a body timestamp (Linear) check its freshness too.
/// </summary>
public static class WebhookGate
{
    /// <summary>The decision for one delivery at <paramref name="path"/> (path and query); <paramref name="header"/> answers a request header by name (case-insensitive), or null.</summary>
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
            return claims is not null
                && string.Equals(claims.Operation, WebhookRoutes.ForwardOperation, StringComparison.Ordinal)
                && string.Equals(claims.Subject, brain, StringComparison.Ordinal)
                && string.Equals(claims.Request, ServiceAssertion.Request("POST", path, body), StringComparison.Ordinal)
                ? new WebhookDecision(WebhookAdmission.Forwarded, claims.Jti, claims.Issuer, claims.ExpiresAt)
                : new WebhookDecision(WebhookAdmission.Refused);
        }

        return WebhookSignature.Holds(scheme, header(scheme.SignatureHeader), body, connectionSecret)
            ? new WebhookDecision(WebhookAdmission.ServiceSigned)
            : new WebhookDecision(WebhookAdmission.Refused);
    }

    /// <summary>
    /// <see cref="Admit(WebhookScheme, Func{string, string?}, ReadOnlySpan{byte}, string, ReadOnlySpan{byte}, string, Func{string, ValueTuple{ECDsa, string}?}, TimeProvider)"/>
    /// over ASP.NET request headers. A header sent more than once counts as absent, except Authorization and the signature header:
    /// a repeated one refuses the delivery, so it can never fall through to the other check.
    /// </summary>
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
