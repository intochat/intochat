using System.Globalization;
using System.Net;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Http;

namespace DigitalBrain.Runtime.Http.Connections.OAuth;

internal static class OAuthDeviceProtocol
{
    public const int DefaultExpiresInSeconds = 900;
    public const int MinExpiresInSeconds = 60;
    public const int MaxExpiresInSeconds = 3600;
    public const int DefaultIntervalSeconds = 5;
    public const int MinIntervalSeconds = 1;
    public const int MaxIntervalSeconds = 60;

    public static Uri ValidateEndpoint(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("An OAuth device endpoint must be a valid absolute HTTPS URL.", nameof(url));
        }
        if (uri.Scheme == "https")
        {
            if (IPAddress.TryParse(uri.DnsSafeHost, out var httpsIp) && !HttpHosts.IsPublicOrLoopback(httpsIp))
            {
                throw new ArgumentException("An OAuth device endpoint may not target a private or link-local IP address.", nameof(url));
            }
            return uri;
        }
        if (uri.Scheme == "http" && IsLoopbackHost(uri.DnsSafeHost)) { return uri; }
        throw new ArgumentException("An OAuth device endpoint must use HTTPS.", nameof(url));
    }

    public static bool IsAllowedVerificationUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host)) { return false; }
        if (uri.Scheme == "https") { return !IPAddress.TryParse(uri.DnsSafeHost, out var httpsIp) || HttpHosts.IsPublicOrLoopback(httpsIp); }
        return uri.Scheme == "http" && IsLoopbackHost(uri.DnsSafeHost);
    }

    public static bool MatchesConnectionId(string flowConnectionKey, string brainId, string expectedConnectionId)
    {
        var (_, flowConnectorId, flowConnectionId) = ConnectionKeys.Parse(flowConnectionKey);
        var unescaped = Uri.UnescapeDataString(expectedConnectionId);
        if (ConnectionKeys.TryParse(unescaped, out var expectedKey))
        {
            return string.Equals(expectedKey.BrainId, brainId, StringComparison.Ordinal)
                && string.Equals(expectedKey.ConnectorId, flowConnectorId, StringComparison.Ordinal)
                && string.Equals(expectedKey.ConnectionId, flowConnectionId, StringComparison.Ordinal);
        }
        return string.Equals(unescaped, flowConnectionId, StringComparison.Ordinal) || string.Equals(expectedConnectionId, flowConnectionId, StringComparison.Ordinal);
    }

    public static (string DeviceCode, string UserCode, string VerificationUri, string? VerificationUriComplete, int ExpiresIn, int Interval) ParseStartPayload(JsonElement root)
    {
        var deviceCode = OAuthHttpProtocol.ReadTokenField(root, "device_code");
        var userCode = ReadRequiredString(root, "user_code", 256);
        var verificationUri = ReadRequiredString(root, "verification_uri", 2048);
        if (!Uri.TryCreate(verificationUri, UriKind.Absolute, out var parsedVerifyUri) || !IsAllowedVerificationUri(parsedVerifyUri))
        {
            throw new OAuthTokenExchangeException(OAuthTokenFailure.InvalidResponse);
        }
        return (
            deviceCode,
            userCode,
            verificationUri,
            ReadOptionalVerificationUriComplete(root),
            ReadIntInRange(root, "expires_in", DefaultExpiresInSeconds, MinExpiresInSeconds, MaxExpiresInSeconds),
            ReadIntInRange(root, "interval", DefaultIntervalSeconds, MinIntervalSeconds, MaxIntervalSeconds));
    }

    private static string? ReadOptionalVerificationUriComplete(JsonElement root)
    {
        if (!root.TryGetProperty("verification_uri_complete", out var prop) || prop.ValueKind != JsonValueKind.String) { return null; }
        var candidate = prop.GetString();
        if (string.IsNullOrWhiteSpace(candidate)) { return null; }
        if (candidate.Length > 2048 || candidate.Any(char.IsControl) || !Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) || !IsAllowedVerificationUri(parsed))
        {
            throw new OAuthTokenExchangeException(OAuthTokenFailure.InvalidResponse);
        }
        return candidate;
    }

    private static string ReadRequiredString(JsonElement root, string property, int maxLength)
    {
        var value = root.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl))
        {
            throw new OAuthTokenExchangeException(OAuthTokenFailure.InvalidResponse);
        }
        return value;
    }

    private static int ReadIntInRange(JsonElement root, string property, int fallback, int min, int max)
    {
        if (!root.TryGetProperty(property, out var element)) { return fallback; }
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var parsed)) { return Math.Clamp(parsed, min, max); }
        if (element.ValueKind == JsonValueKind.String && int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedStr))
        {
            return Math.Clamp(parsedStr, min, max);
        }
        return fallback;
    }

    private static bool IsLoopbackHost(string host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
}
