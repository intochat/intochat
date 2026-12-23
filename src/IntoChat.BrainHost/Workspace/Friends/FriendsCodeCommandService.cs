using System.Security.Cryptography;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.Invites.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps;

internal static partial class FriendsCommandService
{
    private sealed record ResolvedInviteTarget(
        BrainId Brain,
        string AcceptedHash,
        BrainPublicKeys? BundlePublicKeys,
        string? BundleRelayHint);

    public static async Task<Code> MintAsync(FriendsCommandHost host, TimeSpan validity, bool isShortCode)
    {
        await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var now = host.UtcNow();
        var minted = await FriendInviteService.MintAsync(
            host.Book, host.OwnBrain, now, validity,
            host.TryGetRelayClient(), host.Services.GetService<IBrainKeySigner>(), host.ResolveRelayHint(), isShortCode).ConfigureAwait(true);

        var nextPending = FriendsDomain.PruneAndAppendPendingCode(host.GetState().Pending, minted.Pending, now);
        await host.SaveAsync(FriendsDomain.With(host.GetState(), pending: nextPending), [new FriendsChanged("mint")]).ConfigureAwait(true);
        return minted.Code;
    }

    public static async Task RevokeAsync(FriendsCommandHost host, Code code)
    {
        if (!Code.TryParse(code.Value, out var normalized)) { return; }
        var localHash = await host.Book.HashOf(normalized).ConfigureAwait(true);
        var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
        var state = host.GetState();
        var remaining = state.Pending
            .Where(p => !Code.HashesEqual(p.Hash, localHash) && (p.CloudCodeHash is null || !Code.HashesEqual(p.CloudCodeHash, cloudHash)))
            .ToArray();
        if (remaining.Length != state.Pending.Length)
        {
            await host.SaveAsync(FriendsDomain.With(state, pending: remaining), [new FriendsChanged("revoke")]).ConfigureAwait(true);
        }
        await host.Book.Spend(localHash).ConfigureAwait(true);
        if (host.TryGetRelayClient() is { } relay) { await relay.RevokeFriendCodeAsync(cloudHash).ConfigureAwait(true); }
    }

    public static async Task<Friend> RedeemAsync(FriendsCommandHost host, string owner, Code code)
    {
        var now = host.UtcNow();
        var state = host.GetState();
        var (misses, missesSince) = FriendsDomain.CalculateMissWindow(state.Misses, state.MissesSince, now);
        if (FriendsDomain.IsLockedOut(misses)) { throw PersonActs.Refused(); }

        var target = await ResolveRedeemTargetAsync(host, state, code, misses, missesSince, now).ConfigureAwait(true);
        var theirs = await AcceptWithPeerAsync(host, target, owner, misses, missesSince).ConfigureAwait(true);
        var added = await BuildRedeemedFriendAsync(host, target, theirs, now).ConfigureAwait(true);
        var latest = host.GetState();
        await host.SaveAsync(
            FriendsDomain.With(latest, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added)),
            [new FriendAdded(added.Account), new FriendsChanged("redeem", added.Account.Value)]).ConfigureAwait(true);
        if (added.PublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            await keyDir.PinForAsync(host.OwnBrain, target.Brain, added.PublicKeys).ConfigureAwait(true);
        }
        return added;
    }

    public static async Task<Friend> AcceptedAsync(
        FriendsCommandHost host, Caller? caller, string codeHash, string name,
        BrainPublicKeys? publicKeys, string? relayHint, string? avatarUrl = null)
    {
        var (account, brain) = await FriendRelay.Require(
            caller, FriendsDefaults.TypeName, host.Owners, host.ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain) { throw PersonActs.Refused(); }
        if (publicKeys is not null) { BrainPublicKeyValidation.ValidateNistP256(publicKeys); }

        var now = host.UtcNow();
        var match = await MatchOrRecordRefusalAsync(host, codeHash, now).ConfigureAwait(true);
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var added = await PersistAcceptedFriendAsync(host, account, brain, match, name, publicKeys, relayHint, avatarUrl, now).ConfigureAwait(true);
        await ConsumeAcceptedCodeAsync(host, match).ConfigureAwait(true);
        return await BuildOwnCardAsync(host, myPublicKeys, now).ConfigureAwait(true);
    }

    public static async Task UnfriendAsync(FriendsCommandHost host, AccountId friend)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        var state = host.GetState();
        var existing = (state.Friends ?? []).FirstOrDefault(row => row.Account == friend);
        if (existing is null) { return; }

        await host.SaveAsync(
            FriendsDomain.With(state, friends: [.. (state.Friends ?? []).Where(row => row.Account != friend)]),
            [new FriendRemoved(friend), new FriendsChanged("unfriend", friend.Value)]).ConfigureAwait(true);
        if (host.ResourceGrants is not null)
        {
            await host.ResourceGrants.RevokeAllForGranteeAsync(host.OwnBrain, friend).ConfigureAwait(true);
        }
        try { await host.OfferedPeerFriends(existing.Brain).Unfriended().ConfigureAwait(true); }
        catch (UnauthorizedAccessException refused) { LogPeerUnfriendRefused(host.Logger, refused, existing.Brain.Value); }
    }

    public static async Task UnfriendedAsync(FriendsCommandHost host, Caller? caller)
    {
        var (account, brain) = await FriendRelay.Require(
            caller, FriendsDefaults.TypeName, host.Owners, host.ResolveFriendAccountAsync, logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain) { throw PersonActs.Refused(); }

        var target = new AccountId(account);
        using var module = FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain);
        var state = host.GetState();
        if ((state.Friends ?? []).Any(row => row.Account == target))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, friends: [.. (state.Friends ?? []).Where(row => row.Account != target)]),
                [new FriendRemoved(target), new FriendsChanged("unfriend", target.Value)]).ConfigureAwait(true);
        }
        if (host.ResourceGrants is not null)
        {
            await host.ResourceGrants.RevokeAllForGranteeAsync(host.OwnBrain, target).ConfigureAwait(true);
        }
    }

    private static async Task<ResolvedInviteTarget> ResolveRedeemTargetAsync(
        FriendsCommandHost host, FriendsRecord state, Code code, int misses, DateTimeOffset missesSince, DateTimeOffset now)
    {
        if (!Code.TryParse(code.Value, out var normalized)) { throw await RecordMissAsync(host, state, misses, missesSince).ConfigureAwait(true); }
        var hash = await host.Book.HashOf(normalized).ConfigureAwait(true);
        var target = await host.Book.Find(CodePurpose.Friend, hash).ConfigureAwait(true);
        if (target is not null && target.Brain != host.OwnBrain) { return new ResolvedInviteTarget(target.Brain, hash, null, null); }
        if (target is null && host.TryGetRelayClient() is { } relay) { return await ResolveCloudBundleAsync(host, state, relay, normalized, misses, missesSince, now).ConfigureAwait(true); }
        throw await RecordMissAsync(host, state, misses, missesSince).ConfigureAwait(true);
    }

    private static async Task<ResolvedInviteTarget> ResolveCloudBundleAsync(
        FriendsCommandHost host, FriendsRecord state, IBrainRelayClient relay, Code normalized, int misses, DateTimeOffset missesSince, DateTimeOffset now)
    {
        var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
        FriendCodeBundle? bundle;
        try { bundle = await relay.ResolveFriendCodeAsync(cloudHash).ConfigureAwait(true); }
        catch (CryptographicException) { throw await RecordMissAsync(host, state, misses, missesSince).ConfigureAwait(true); }

        if (bundle is null || !string.Equals(bundle.CodeHash, cloudHash, StringComparison.Ordinal)
            || bundle.BrainId == host.OwnBrain || !FriendCodeBundleSigner.Verify(bundle, now))
        {
            throw await RecordMissAsync(host, state, misses, missesSince).ConfigureAwait(true);
        }
        return new ResolvedInviteTarget(bundle.BrainId, cloudHash, bundle.ToPublicKeys(), string.IsNullOrWhiteSpace(bundle.RelayOrigin) ? null : bundle.RelayOrigin.Trim());
    }

    private static async Task<Friend> AcceptWithPeerAsync(
        FriendsCommandHost host, ResolvedInviteTarget target, string owner, int misses, DateTimeOffset missesSince)
    {
        var (myName, myAvatar, myPublicKeys, myRelayHint) = await ReadSelfIdentityAsync(host, owner).ConfigureAwait(true);
        IDisposable? transientKeyScope = null;
        if (target.BundlePublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } directory)
        {
            transientKeyScope = await directory.BeginTransientHandshakeKeyAsync(host.OwnBrain, target.Brain, target.BundlePublicKeys).ConfigureAwait(true);
        }
        try { return await host.OfferedPeerFriends(target.Brain).Accepted(target.AcceptedHash, myName, myPublicKeys, myRelayHint, myAvatar).ConfigureAwait(true); }
        catch (UnauthorizedAccessException) { await host.StoreAsync(FriendsDomain.With(host.GetState(), misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true); throw; }
        finally { transientKeyScope?.Dispose(); }
    }

    private static async Task<Friend> BuildRedeemedFriendAsync(
        FriendsCommandHost host, ResolvedInviteTarget target, Friend theirs, DateTimeOffset now)
    {
        if (theirs.PublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(theirs.PublicKeys);
            if (target.BundlePublicKeys is not null && !target.BundlePublicKeys.Matches(theirs.PublicKeys))
            {
                throw new CryptographicException($"Accepted friend keys from '{target.Brain.Value}' did not match the signed rendezvous bundle.");
            }
        }
        var account = await host.Owners.OwnerAccount(target.Brain).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(account)) { account = theirs.Account.Value; }
        if (string.IsNullOrWhiteSpace(account)) { throw PersonActs.Refused(); }

        var keys = theirs.PublicKeys ?? target.BundlePublicKeys;
        var hint = !string.IsNullOrWhiteSpace(theirs.RelayHint) ? theirs.RelayHint.Trim() : target.BundleRelayHint;
        var avatar = string.IsNullOrWhiteSpace(theirs.AvatarUrl) ? null : theirs.AvatarUrl.Trim();
        var name = !string.IsNullOrWhiteSpace(theirs.Name) ? theirs.Name : account;
        return new Friend(new AccountId(account), target.Brain, name, now, keys, hint, avatar);
    }
}
