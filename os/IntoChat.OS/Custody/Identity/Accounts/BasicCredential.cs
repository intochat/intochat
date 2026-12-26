using System.Security.Cryptography;
using System.Text;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Identity.Accounts;

public static partial class AccountSession
{
    private const string BasicScheme = "Basic";
    private const int MaxEncodedCredentialChars = 1024;
    private static readonly string[] ForwardingHeaderNames = ["X-Forwarded-For", "Forwarded", "X-Original-For"];

    internal enum PresenceCheckResult { Absent, Valid, Invalid }

    internal static PresenceCheckResult VerifyPresenceProof(HttpRequest request, IdentityPosture? posture, IPresenceProof? presenceProof)
    {
        if (posture != IdentityPosture.Open) { return PresenceCheckResult.Absent; }
        if (!IsValidUnixPresenceTransport(request)) { return PresenceCheckResult.Invalid; }

        if (request.Headers.TryGetValue(PresenceProof.HeaderName, out var presenceHeaders) && presenceHeaders.Count > 0)
        {
            return presenceHeaders.Count == 1 && presenceProof is not null && presenceProof.MatchesHeader(presenceHeaders[0])
                ? PresenceCheckResult.Valid
                : PresenceCheckResult.Invalid;
        }

        if (request.Cookies.TryGetValue(PresenceProof.CookieName, out var presenceCookie) && !string.IsNullOrEmpty(presenceCookie))
        {
            return presenceProof is not null && PresenceProofValidator.IsSameOriginRequest(request) && presenceProof.MatchesCookie(presenceCookie)
                ? PresenceCheckResult.Valid
                : PresenceCheckResult.Invalid;
        }

        return PresenceCheckResult.Absent;
    }

    private static bool IsValidUnixPresenceTransport(HttpRequest request)
    {
        if (request.HttpContext.Features.Get<IUnixPeerIdentityFeature>() is not { IsUnixDomainSocket: true } udsFeature)
        {
            return true;
        }

        if (ForwardingHeaderNames.Any(request.Headers.ContainsKey)) { return false; }
        return !OperatingSystem.IsLinux() || udsFeature.Peer is not null;
    }

    internal sealed class BasicCredential
    {
        private readonly byte[] _expected;

        private BasicCredential(string username, string password)
            => _expected = Encoding.UTF8.GetBytes($"{username}:{password}");

        public string Username { get; private init; } = "";

        public string NormalizedLogin => string.Equals(Username, DefaultLogin, StringComparison.Ordinal) ? DefaultLogin : Username;

        public static BasicCredential? FromOptions(AuthOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var username = options.Username;
            var password = options.Password;
            return string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)
                ? null
                : new BasicCredential(username, password) { Username = username };
        }

        public bool Matches(string? authorizationHeader)
        {
            if (string.IsNullOrEmpty(authorizationHeader)) { return false; }
            var separator = authorizationHeader.IndexOf(' ');
            if (separator <= 0 || !authorizationHeader.AsSpan(0, separator).Equals(BasicScheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var encoded = authorizationHeader.AsSpan(separator + 1).Trim();
            if (encoded.Length is 0 or > MaxEncodedCredentialChars) { return false; }

            Span<byte> presented = stackalloc byte[MaxEncodedCredentialChars / 4 * 3];
            return Convert.TryFromBase64Chars(encoded, presented, out var written)
                && CryptographicOperations.FixedTimeEquals(presented[..written], _expected);
        }
    }
}
