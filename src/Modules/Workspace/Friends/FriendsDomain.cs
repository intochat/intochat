using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Handles;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Pure DDD domain rules and value helpers for the Friends bounded context.
/// Zero Orleans, HTTP, or storage dependencies.
/// </summary>
internal static class FriendsDomain
{
    public const int KeptCodes = 5;
    public static readonly TimeSpan ShortCodeValidity = TimeSpan.FromMinutes(15);

    public static string NormalizeHandleInput(string? raw)
        => IHandleDirectory.Normalize(raw?.Trim().TrimStart('@').Trim() ?? string.Empty);

    public static bool TryNormalizeHandle(string? raw, out string normalized)
    {
        normalized = NormalizeHandleInput(raw);
        return IHandleDirectory.IsValid(normalized);
    }

    public static string ValidateHandle(string? raw, string paramName)
    {
        var normalized = NormalizeHandleInput(raw);
        if (!IHandleDirectory.IsValid(normalized))
        {
            throw new ArgumentException("Handles must be 3-32 lowercase letters, digits, or hyphens.", paramName);
        }

        return normalized;
    }

    public static (int Misses, DateTimeOffset MissesSince) CalculateMissWindow(
        int currentMisses,
        DateTimeOffset currentMissesSince,
        DateTimeOffset now)
    {
        var misses = currentMissesSince != default && now - currentMissesSince < Code.Validity ? currentMisses : 0;
        var missesSince = misses == 0 ? now : currentMissesSince;
        return (misses, missesSince);
    }

    public static bool IsLockedOut(int misses) => misses >= Code.MaxMisses;

    public static PendingFriendCode? FindMatchingPendingCode(
        PendingFriendCode[] pending,
        string codeHash,
        DateTimeOffset now)
        => pending.FirstOrDefault(item =>
            item.ExpiresAt > now
            && (Code.HashesEqual(item.Hash, codeHash)
                || (item.CloudCodeHash is not null && Code.HashesEqual(item.CloudCodeHash, codeHash))));

    public static PendingFriendCode[] PruneAndAppendPendingCode(
        PendingFriendCode[] pending,
        PendingFriendCode minted,
        DateTimeOffset now)
    {
        var live = pending.Where(existing => existing.ExpiresAt > now).TakeLast(KeptCodes - 1);
        return [.. live, minted];
    }

    public static ActiveFriendCodeDto[] ActiveCodes(PendingFriendCode[] pending, DateTimeOffset now)
        => [.. pending
            .Where(item => item.ExpiresAt > now && !string.IsNullOrWhiteSpace(item.Code))
            .OrderByDescending(static item => item.ExpiresAt)
            .Select(static item => new ActiveFriendCodeDto(item.Code!, item.ExpiresAt, item.IsShortCode))];

    public static Friend[] UpsertFriend(Friend[] existing, Friend added)
    {
        var prior = existing.FirstOrDefault(row => row.Account == added.Account || row.Brain == added.Brain);
        if (prior is not null)
        {
            if (prior.Brain == added.Brain && prior.Account != added.Account)
            {
                throw new CryptographicException(
                    $"Friend brain '{added.Brain.Value}' is already bound to account '{prior.Account.Value}' and cannot be silently rebound to '{added.Account.Value}'.");
            }

            if (prior.PublicKeys is { } pinned)
            {
                if (added.PublicKeys is { } incoming && !pinned.Matches(incoming))
                {
                    throw new CryptographicException(
                        $"Public keys for friend brain '{added.Brain.Value}' are already pinned and cannot be silently replaced without a signed key-rotation proof.");
                }

                if (added.PublicKeys is null)
                {
                    added = added with { PublicKeys = pinned };
                }
            }

            if (string.IsNullOrWhiteSpace(added.RelayHint) && !string.IsNullOrWhiteSpace(prior.RelayHint))
            {
                added = added with { RelayHint = prior.RelayHint };
            }

            if (string.IsNullOrWhiteSpace(added.AvatarUrl) && !string.IsNullOrWhiteSpace(prior.AvatarUrl))
            {
                added = added with { AvatarUrl = prior.AvatarUrl };
            }
        }

        return [.. existing.Where(row => row.Account != added.Account && row.Brain != added.Brain), added];
    }

    public static byte[] FriendRequestPayloadBytes(
        string requestId,
        BrainId fromBrain,
        BrainId toBrain,
        DateTimeOffset createdAt)
        => Encoding.UTF8.GetBytes($"friend-req-v1|{requestId}|{fromBrain.Value}|{toBrain.Value}|{createdAt.ToUnixTimeSeconds()}");

    public static void VerifyFriendRequestSignature(FriendRequest request, BrainPublicKeys keys)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(keys);
        var sigBytes = Convert.FromBase64String(request.SignatureBase64!);
        using var verify = ECDsa.Create();
        verify.ImportSubjectPublicKeyInfo(keys.SigningKey, out _);
        var payload = FriendRequestPayloadBytes(request.RequestId, request.FromBrain, request.ToBrain, request.CreatedAt);
        if (!verify.VerifyData(payload, sigBytes, HashAlgorithmName.SHA256))
        {
            throw new CryptographicException($"Friend request '{request.RequestId}' signature verification failed.");
        }
    }

    public static string? ResolveFriendHandle(
        Friend friend,
        FriendRequest[] incomingRequests,
        FriendRequest[] outgoingRequests)
    {
        var fromIncoming = incomingRequests
            .Where(r => r.FromBrain == friend.Brain && !string.IsNullOrWhiteSpace(r.FromHandle))
            .OrderByDescending(static r => r.CreatedAt)
            .FirstOrDefault()?.FromHandle;
        if (!string.IsNullOrWhiteSpace(fromIncoming))
        {
            return NormalizeHandleInput(fromIncoming);
        }

        var fromOutgoing = outgoingRequests
            .Where(r => r.ToBrain == friend.Brain && !string.IsNullOrWhiteSpace(r.ToHandle))
            .OrderByDescending(static r => r.CreatedAt)
            .FirstOrDefault()?.ToHandle;
        if (!string.IsNullOrWhiteSpace(fromOutgoing))
        {
            return NormalizeHandleInput(fromOutgoing);
        }

        return null;
    }

    public static string? ResolveDirectThreadId(
        BrainId ownBrain,
        Friend friend,
        ThreadEntry[] directEntries,
        string? friendHandle = null)
    {
        if (directEntries.Length == 0)
        {
            return null;
        }

        // 0. The link the roster stored when the DM was created or adopted.
        if (!string.IsNullOrWhiteSpace(friend.DirectThread) && ThreadRef.TryParse(friend.DirectThread, out var linked))
        {
            var linkedNeuron = linked.ToNeuronId();
            foreach (var entry in directEntries)
            {
                if (entry.Kind != ThreadKind.DirectPerson)
                {
                    continue;
                }

                if ((entry.Thread is { } thread && thread == linkedNeuron)
                    || (entry.Thread is null && string.Equals(entry.Id, linked.ShortKey, StringComparison.Ordinal)))
                {
                    return entry.Id;
                }
            }
        }

        // 1. Remote-hosted DirectPerson thread owned by the friend's brain.
        foreach (var entry in directEntries)
        {
            if (entry.Kind == ThreadKind.DirectPerson
                && entry.Thread is { } remote
                && remote.Brain != ownBrain
                && remote.Brain == friend.Brain)
            {
                return entry.Id;
            }
        }

        // 2. Deterministic local DM id conventions ("dm-{brain}" or "dm-{account}") — legacy, until
        // the link above is adopted for a DM created before it existed.
        var brainDmKey = $"dm-{friend.Brain.Value}";
        var accountDmKey = $"dm-{friend.Account.Value}";
        foreach (var entry in directEntries)
        {
            if (entry.Kind != ThreadKind.DirectPerson)
            {
                continue;
            }

            if (string.Equals(entry.Id, brainDmKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Id, accountDmKey, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Id;
            }
        }

        // 3. Local-hosted DirectPerson thread titled with the friend's name, account, or handle.
        foreach (var entry in directEntries)
        {
            if (entry.Kind != ThreadKind.DirectPerson)
            {
                continue;
            }

            var title = entry.Title.Trim();
            if ((!string.IsNullOrWhiteSpace(friend.Name) && string.Equals(title, friend.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                || string.Equals(title, friend.Account.Value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(title, "@" + friend.Account.Value, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(friendHandle)
                    && (string.Equals(title, friendHandle, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(title, "@" + friendHandle, StringComparison.OrdinalIgnoreCase))))
            {
                return entry.Id;
            }
        }

        return null;
    }

    public static FriendsRecord With(
        FriendsRecord current,
        PendingFriendCode[]? pending = null,
        int? refused = null,
        Friend[]? friends = null,
        int? misses = null,
        DateTimeOffset? missesSince = null,
        FriendRequest[]? incomingRequests = null,
        FriendRequest[]? outgoingRequests = null)
        => new()
        {
            Pending = pending ?? current.Pending,
            Refused = refused ?? current.Refused,
            Friends = friends ?? current.Friends,
            Misses = misses ?? current.Misses,
            MissesSince = missesSince ?? current.MissesSince,
            SigningKeyPkcs8 = current.SigningKeyPkcs8,
            ExchangeKeyPkcs8 = current.ExchangeKeyPkcs8,
            IncomingRequests = incomingRequests ?? current.IncomingRequests,
            OutgoingRequests = outgoingRequests ?? current.OutgoingRequests,
        };
}
