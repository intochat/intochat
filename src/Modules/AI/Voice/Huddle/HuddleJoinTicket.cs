using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.AI.Voice.Huddle;

/// <summary>
/// Short-lived, room-scoped HMAC-SHA256 capability ticket authenticating WebSocket huddle joins
/// over localhost, Cloudflare Tunnel (<c>wss://</c>), or Cloud Circle relays.
/// </summary>
internal static class HuddleJoinTicket
{
    public static string Issue(
        string brainId,
        string roomId,
        string participantHandle,
        TimeSpan ttl,
        ReadOnlySpan<byte> secret,
        DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(participantHandle);

        var expiresUnix = (now ?? DateTimeOffset.UtcNow).Add(ttl).ToUnixTimeSeconds();
        var payload = $"{brainId.Trim()}|{roomId.Trim()}|{participantHandle.Trim()}|{expiresUnix}";
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var mac = HMACSHA256.HashData(secret, payloadBytes);
        return $"{Convert.ToBase64String(payloadBytes)}.{Convert.ToBase64String(mac)}";
    }

    public static bool TryValidate(
        string? token,
        string expectedBrainId,
        string expectedRoomId,
        ReadOnlySpan<byte> secret,
        out string participantHandle,
        DateTimeOffset? now = null)
    {
        participantHandle = string.Empty;
        if (string.IsNullOrWhiteSpace(token)) { return false; }

        var dot = token.IndexOf('.');
        if (dot <= 0 || dot >= token.Length - 1) { return false; }

        byte[] payloadBytes;
        byte[] providedMac;
        try
        {
            payloadBytes = Convert.FromBase64String(token[..dot]);
            providedMac = Convert.FromBase64String(token[(dot + 1)..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expectedMac = HMACSHA256.HashData(secret, payloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(providedMac, expectedMac))
        {
            return false;
        }

        var parts = Encoding.UTF8.GetString(payloadBytes).Split('|');
        if (parts.Length != 4) { return false; }
        if (!string.Equals(parts[0], expectedBrainId.Trim(), StringComparison.Ordinal)) { return false; }
        if (!string.Equals(parts[1], expectedRoomId.Trim(), StringComparison.Ordinal)) { return false; }
        if (!long.TryParse(parts[3], out var expiresUnix)) { return false; }

        var currentUnix = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (currentUnix > expiresUnix) { return false; }

        participantHandle = parts[2];
        return !string.IsNullOrWhiteSpace(participantHandle);
    }
}
