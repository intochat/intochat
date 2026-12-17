using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.Apps.Spaces;

/// <summary>
/// Parser, generator, and HMAC-SHA256 token verifier for IntoChat Space deep-link invites:
/// <c>intochat://space/v1?space=&lt;id&gt;&amp;host=&lt;brainId&gt;&amp;role=&lt;role&gt;&amp;exp=&lt;unix&gt;&amp;token=&lt;sig&gt;</c>.
/// </summary>
internal static class SpaceInviteUri
{
    public const string Scheme = "intochat";
    public const string Host = "space";
    public const string VersionPath = "/v1";
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromDays(7);
    public static readonly TimeSpan MaxTtl = TimeSpan.FromDays(30);

    public sealed record ParsedInvite(
        string SpaceId,
        string HostBrainId,
        SpaceRole GrantedRole,
        long ExpiresUnixSeconds,
        string Token)
    {
        public DateTimeOffset ExpiresAtUtc => DateTimeOffset.FromUnixTimeSeconds(ExpiresUnixSeconds);
        public bool IsExpired(DateTimeOffset now) => now >= ExpiresAtUtc;
    }

    public static string Generate(
        string spaceId,
        string hostBrainId,
        SpaceRole grantedRole,
        DateTimeOffset now,
        TimeSpan? ttl = null,
        ReadOnlySpan<byte> signingSecret = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostBrainId);
        if (signingSecret.IsEmpty)
        {
            throw new ArgumentException("A non-empty per-space signing secret is required.", nameof(signingSecret));
        }
        if (grantedRole == SpaceRole.Owner)
        {
            throw new ArgumentOutOfRangeException(nameof(grantedRole), "Invite URIs cannot grant Owner role.");
        }

        var duration = ttl ?? DefaultTtl;
        if (duration <= TimeSpan.Zero || duration > MaxTtl)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), $"Invite TTL must be between 1 second and {MaxTtl.TotalDays:0} days.");
        }

        var cleanSpace = SpaceAggregate.Slugify(spaceId, ISpace.DefaultKey);
        var cleanHost = hostBrainId.Trim();
        var exp = (now + duration).ToUnixTimeSeconds();
        var token = ComputeToken(cleanSpace, cleanHost, grantedRole, exp, signingSecret);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Scheme}://{Host}{VersionPath}?space={Uri.EscapeDataString(cleanSpace)}&host={Uri.EscapeDataString(cleanHost)}&role={grantedRole}&exp={exp}&token={token}");
    }

    public static bool TryParse(string? rawUri, out ParsedInvite? invite)
    {
        invite = null;
        if (string.IsNullOrWhiteSpace(rawUri)
            || !Uri.TryCreate(rawUri.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.AbsolutePath, VersionPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("space", out var space) || string.IsNullOrWhiteSpace(space)
            || !query.TryGetValue("host", out var host) || string.IsNullOrWhiteSpace(host)
            || !query.TryGetValue("role", out var roleRaw) || !Enum.TryParse<SpaceRole>(roleRaw, ignoreCase: true, out var role)
            || role == SpaceRole.Owner
            || !query.TryGetValue("exp", out var expRaw)
            || !long.TryParse(expRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var exp)
            || exp <= 0
            || !query.TryGetValue("token", out var token) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        invite = new ParsedInvite(space.Trim(), host.Trim(), role, exp, token.Trim());
        return true;
    }

    public static ParsedInvite Parse(string rawUri)
        => TryParse(rawUri, out var parsed) && parsed is not null
            ? parsed
            : throw new FormatException("Invalid IntoChat Space invite URI.");

    public static bool Verify(ParsedInvite invite, DateTimeOffset now, ReadOnlySpan<byte> signingSecret = default)
    {
        ArgumentNullException.ThrowIfNull(invite);
        if (signingSecret.IsEmpty || invite.GrantedRole == SpaceRole.Owner || invite.IsExpired(now))
        {
            return false;
        }

        var expected = ComputeToken(invite.SpaceId, invite.HostBrainId, invite.GrantedRole, invite.ExpiresUnixSeconds, signingSecret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(invite.Token.ToLowerInvariant()),
            Encoding.ASCII.GetBytes(expected));
    }

    internal static string ComputeToken(
        string spaceId,
        string hostBrainId,
        SpaceRole role,
        long expUnix,
        ReadOnlySpan<byte> signingSecret)
    {
        if (signingSecret.IsEmpty)
        {
            throw new ArgumentException("A non-empty per-space signing secret is required.", nameof(signingSecret));
        }

        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-space-v1|{spaceId}|{hostBrainId}|{role}|{expUnix}");
        var payload = Encoding.UTF8.GetBytes(canonical);
        Span<byte> keyBuf = stackalloc byte[32];
        SHA256.HashData(signingSecret, keyBuf);

        Span<byte> mac = stackalloc byte[32];
        HMACSHA256.HashData(keyBuf, payload, mac);
        return Convert.ToHexStringLower(mac[..16]);
    }

    private static Dictionary<string, string> ParseQuery(string rawQuery)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = rawQuery.TrimStart('?');
        if (trimmed.Length == 0)
        {
            return map;
        }

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || eq + 1 >= pair.Length)
            {
                continue;
            }

            var k = Uri.UnescapeDataString(pair[..eq]);
            var v = Uri.UnescapeDataString(pair[(eq + 1)..]);
            map[k] = v;
        }

        return map;
    }
}
