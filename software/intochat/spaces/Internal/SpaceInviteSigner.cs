using IntoChat.Software.Spaces.Contracts;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Software.Spaces.Internal;

internal sealed class SpaceInviteSigner
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public SignedSpaceInvite Sign(string spaceId, SpaceRole role, DateTimeOffset expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spaceId);
        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var payload = BuildCanonicalPayload(spaceId, role, expiresAtUtc, nonce);
        var mac = HMACSHA256.HashData(_key, payload);
        return new SignedSpaceInvite(spaceId, role, expiresAtUtc, nonce, Convert.ToHexStringLower(mac));
    }

    public bool Verify(SignedSpaceInvite invite, string expectedSpaceId, DateTimeOffset nowUtc)
    {
        if (invite is null
            || !string.Equals(invite.SpaceId, expectedSpaceId, StringComparison.Ordinal)
            || invite.ExpiresAtUtc <= nowUtc
            || string.IsNullOrWhiteSpace(invite.Nonce)
            || string.IsNullOrWhiteSpace(invite.SignatureHex))
        {
            return false;
        }

        byte[] provided;
        try
        {
            provided = Convert.FromHexString(invite.SignatureHex);
        }
        catch (FormatException)
        {
            return false;
        }

        var payload = BuildCanonicalPayload(invite.SpaceId, invite.Role, invite.ExpiresAtUtc, invite.Nonce);
        var expected = HMACSHA256.HashData(_key, payload);
        return provided.Length == expected.Length
            && CryptographicOperations.FixedTimeEquals(provided, expected);
    }

    private static byte[] BuildCanonicalPayload(string spaceId, SpaceRole role, DateTimeOffset expiresAtUtc, string nonce)
    {
        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{spaceId}|{(int)role}|{expiresAtUtc.ToUnixTimeSeconds()}|{nonce}");
        return Encoding.UTF8.GetBytes(canonical);
    }
}
