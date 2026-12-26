using IntoChat.Sdk.Identity.Friends;
using System.Security.Cryptography;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Friends;

internal sealed class FriendRoster(FriendsRecord state)
{
    public const int KeptCodes = 5;
    public static readonly TimeSpan ShortCodeValidity = TimeSpan.FromMinutes(15);

    private readonly List<Friend> _friends = [.. state.Friends ?? []];
    private readonly List<PendingFriendCode> _pending = [.. state.Pending];
    private int _misses = state.Misses;
    private DateTimeOffset _missesSince = state.MissesSince;
    private int _refused = state.Refused;

    public Friend[] Friends => [.. _friends];

    public bool IsFriend(AccountId account) => _friends.Any(f => f.Account == account);

    public AccountId? AccountOf(BrainId brain) => _friends.FirstOrDefault(f => f.Brain == brain)?.Account;

    public Signal[] RecordMinted(PendingFriendCode code, DateTimeOffset now)
    {
        _pending.RemoveAll(p => p.ExpiresAt <= now);
        while (_pending.Count >= KeptCodes) { _pending.RemoveAt(0); }
        _pending.Add(code);
        return [new FriendsChanged("mint")];
    }

    public bool RevokePending(string localHash, string cloudHash)
        => _pending.RemoveAll(p =>
            Code.HashesEqual(p.Hash, localHash)
            || (p.CloudCodeHash is not null && Code.HashesEqual(p.CloudCodeHash, cloudHash))) > 0;

    public void EnsureNotLockedOut(DateTimeOffset now)
    {
        if (_missesSince == default || now - _missesSince >= Code.Validity)
        {
            _misses = 0;
            _missesSince = now;
        }
        if (_misses >= Code.MaxMisses) { throw PersonActs.Refused(); }
    }

    public void RecordMiss(DateTimeOffset now)
    {
        EnsureNotLockedOut(now);
        _misses++;
    }

    public PendingFriendCode? TryConsumeCode(string codeHash, DateTimeOffset now)
    {
        var match = _pending.FirstOrDefault(p =>
            p.ExpiresAt > now
            && (Code.HashesEqual(p.Hash, codeHash)
                || (p.CloudCodeHash is not null && Code.HashesEqual(p.CloudCodeHash, codeHash))));

        if (match is null)
        {
            if (++_refused >= Code.MaxMisses)
            {
                _pending.Clear();
                _refused = 0;
            }
            return null;
        }

        _pending.RemoveAll(p => p == match || p.ExpiresAt <= now);
        _refused = 0;
        return match;
    }

    public Signal[] Upsert(Friend incoming)
    {
        var idx = _friends.FindIndex(f => f.Account == incoming.Account || f.Brain == incoming.Brain);
        if (idx >= 0)
        {
            _friends[idx] = MergeAndVerifyPin(_friends[idx], incoming);
        }
        else
        {
            _friends.Add(incoming);
        }
        return [new FriendAdded(incoming.Account), new FriendsChanged("redeem", incoming.Account.Value)];
    }

    public (Friend? Removed, Signal[] Signals) Remove(AccountId account)
    {
        var existing = _friends.FirstOrDefault(f => f.Account == account);
        if (existing is null) { return (null, []); }
        _friends.Remove(existing);
        return (existing, [new FriendRemoved(account), new FriendsChanged("unfriend", account.Value)]);
    }

    public FriendsRecord Snapshot() => new()
    {
        Pending = [.. _pending],
        Refused = _refused,
        Friends = [.. _friends],
        Misses = _misses,
        MissesSince = _missesSince,
    };

    private static Friend MergeAndVerifyPin(Friend prior, Friend incoming)
    {
        if (prior.Brain == incoming.Brain && prior.Account != incoming.Account)
        {
            throw new CryptographicException($"Friend brain '{incoming.Brain.Value}' is already bound to account '{prior.Account.Value}' and cannot be silently rebound to '{incoming.Account.Value}'.");
        }
        if (prior.PublicKeys is { } pinned)
        {
            if (incoming.PublicKeys is { } next && !pinned.Matches(next))
            {
                throw new CryptographicException($"Public keys for friend brain '{incoming.Brain.Value}' are already pinned and cannot be silently replaced without a signed key-rotation proof.");
            }
            incoming = incoming with { PublicKeys = incoming.PublicKeys ?? pinned };
        }
        return incoming with
        {
            RelayHint = string.IsNullOrWhiteSpace(incoming.RelayHint) ? prior.RelayHint : incoming.RelayHint,
            AvatarUrl = string.IsNullOrWhiteSpace(incoming.AvatarUrl) ? prior.AvatarUrl : incoming.AvatarUrl,
        };
    }
}
