using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed record FriendsCommandHost(
    BrainId OwnBrain,
    IServiceProvider Services,
    IBrainOwners Owners,
    ICodeBook Book,
    IOffers Offers,
    Func<FriendsRecord> GetState,
    Func<DateTimeOffset> UtcNow,
    Func<FriendsRecord, Task> StoreAsync,
    Func<FriendsRecord, Signal[], Task> SaveAsync,
    Func<Task<ProfileState>> ReadProfileAsync,
    Func<Task<BrainPublicKeys>> EnsurePublicKeysAsync,
    Func<BrainId, IFriends> OfferedPeerFriends,
    Func<string, Task<string?>> ResolveHandleBrainAsync,
    Func<BrainId, CancellationToken, ValueTask<string?>> ResolveFriendAccountAsync,
    ILogger Logger)
{
    public IBrainRelayClient? TryGetRelayClient()
        => Services.GetService<IBrainRelayClientProvider>()?.TryGetClient()
            ?? Services.GetService<IBrainRelayClient>();

    public string? ResolveRelayHint()
        => Services.GetService<IBrainRelayClientProvider>()?.RelayBaseUri?.GetLeftPart(UriPartial.Authority);
}

/// <summary>
/// CQRS command service for <see cref="FriendsNeuron"/> covering Friend Code mint/revoke/redeem,
/// unfriending, and mutual <c>@handle</c> friend request lifecycle.
/// Routes all cross-brain peer calls via <see cref="BindingTarget.Offered"/> and pins peer public keys
/// only after mutual acceptance (never on unsolicited receive).
/// </summary>
internal static class FriendsCommandService
{
    public static async Task<Code> MintAsync(FriendsCommandHost host, TimeSpan validity, bool isShortCode)
    {
        await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var now = host.UtcNow();
        var minted = await FriendInviteService.MintAsync(
            host.Book,
            host.OwnBrain,
            now,
            validity,
            host.TryGetRelayClient(),
            host.Services.GetService<IBrainKeySigner>(),
            host.ResolveRelayHint(),
            isShortCode).ConfigureAwait(true);

        var nextPending = FriendsDomain.PruneAndAppendPendingCode(host.GetState().Pending, minted.Pending, now);
        await host.SaveAsync(
            FriendsDomain.With(host.GetState(), pending: nextPending),
            [new FriendsChanged("mint")]).ConfigureAwait(true);
        return minted.Code;
    }

    public static async Task RevokeAsync(FriendsCommandHost host, Code code)
    {
        if (!Code.TryParse(code.Value, out var normalized))
        {
            return;
        }

        var localHash = await host.Book.HashOf(normalized).ConfigureAwait(true);
        var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
        var state = host.GetState();
        var remaining = state.Pending
            .Where(pending =>
                !Code.HashesEqual(pending.Hash, localHash)
                && (pending.CloudCodeHash is null || !Code.HashesEqual(pending.CloudCodeHash, cloudHash)))
            .ToArray();

        if (remaining.Length != state.Pending.Length)
        {
            await host.SaveAsync(
                FriendsDomain.With(state, pending: remaining),
                [new FriendsChanged("revoke")]).ConfigureAwait(true);
        }

        await host.Book.Spend(localHash).ConfigureAwait(true);
        if (host.TryGetRelayClient() is { } relay)
        {
            await relay.RevokeFriendCodeAsync(cloudHash).ConfigureAwait(true);
        }
    }

    public static async Task<Friend> RedeemAsync(FriendsCommandHost host, string owner, Code code)
    {
        var now = host.UtcNow();
        var state = host.GetState();
        var (misses, missesSince) = FriendsDomain.CalculateMissWindow(state.Misses, state.MissesSince, now);
        if (FriendsDomain.IsLockedOut(misses))
        {
            throw PersonActs.Refused();
        }

        if (!Code.TryParse(code.Value, out var normalized))
        {
            await host.StoreAsync(FriendsDomain.With(state, misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
            throw PersonActs.Refused();
        }

        var hash = await host.Book.HashOf(normalized).ConfigureAwait(true);
        var target = await host.Book.Find(CodePurpose.Friend, hash).ConfigureAwait(true);

        BrainId targetBrain;
        string acceptedHash;
        BrainPublicKeys? bundlePublicKeys = null;
        string? bundleRelayHint = null;

        if (target is not null && target.Brain != host.OwnBrain)
        {
            targetBrain = target.Brain;
            acceptedHash = hash;
        }
        else if (target is null && host.TryGetRelayClient() is { } relay)
        {
            var cloudHash = FriendCodeBundleSigner.ComputeCodeHash(normalized.Value);
            FriendCodeBundle? bundle;
            try
            {
                bundle = await relay.ResolveFriendCodeAsync(cloudHash).ConfigureAwait(true);
            }
            catch (CryptographicException)
            {
                await host.StoreAsync(FriendsDomain.With(state, misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
                throw PersonActs.Refused();
            }

            if (bundle is null
                || !string.Equals(bundle.CodeHash, cloudHash, StringComparison.Ordinal)
                || bundle.BrainId == host.OwnBrain
                || !FriendCodeBundleSigner.Verify(bundle, now))
            {
                await host.StoreAsync(FriendsDomain.With(state, misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
                throw PersonActs.Refused();
            }

            targetBrain = bundle.BrainId;
            acceptedHash = cloudHash;
            bundlePublicKeys = bundle.ToPublicKeys();
            bundleRelayHint = string.IsNullOrWhiteSpace(bundle.RelayOrigin) ? null : bundle.RelayOrigin.Trim();
        }
        else
        {
            await host.StoreAsync(FriendsDomain.With(state, misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
            throw PersonActs.Refused();
        }

        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName
            : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var myRelayHint = host.ResolveRelayHint();

        // Transient, rollbackable handshake key prevents an unverified/forged bundle from poisoning IBrainKeyDirectory.
        IDisposable? transientKeyScope = null;
        if (bundlePublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } directory)
        {
            transientKeyScope = await directory.BeginTransientHandshakeKeyAsync(host.OwnBrain, targetBrain, bundlePublicKeys).ConfigureAwait(true);
        }

        Friend theirs;
        try
        {
            theirs = await host.OfferedPeerFriends(targetBrain)
                .Accepted(acceptedHash, myName, myPublicKeys, myRelayHint, myAvatar)
                .ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException)
        {
            await host.StoreAsync(FriendsDomain.With(host.GetState(), misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
            throw;
        }
        finally
        {
            transientKeyScope?.Dispose();
        }

        if (theirs.PublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(theirs.PublicKeys);
            if (bundlePublicKeys is not null && !bundlePublicKeys.Matches(theirs.PublicKeys))
            {
                throw new CryptographicException($"Accepted friend keys from '{targetBrain.Value}' did not match the signed rendezvous bundle.");
            }
        }

        var account = await host.Owners.OwnerAccount(targetBrain).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(account))
        {
            account = theirs.Account.Value;
        }

        if (string.IsNullOrWhiteSpace(account))
        {
            throw PersonActs.Refused();
        }

        var persistedKeys = theirs.PublicKeys ?? bundlePublicKeys;
        var persistedRelayHint = !string.IsNullOrWhiteSpace(theirs.RelayHint) ? theirs.RelayHint.Trim() : bundleRelayHint;
        var persistedAvatar = string.IsNullOrWhiteSpace(theirs.AvatarUrl) ? null : theirs.AvatarUrl.Trim();
        var name = !string.IsNullOrWhiteSpace(theirs.Name) ? theirs.Name : account;
        var added = new Friend(new AccountId(account), targetBrain, name, now, persistedKeys, persistedRelayHint, persistedAvatar);
        var latest = host.GetState();

        await host.SaveAsync(
            FriendsDomain.With(latest, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added)),
            [new FriendAdded(added.Account), new FriendsChanged("redeem", added.Account.Value)]).ConfigureAwait(true);

        if (persistedKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            await keyDir.PinForAsync(host.OwnBrain, targetBrain, persistedKeys).ConfigureAwait(true);
        }

        return added;
    }

    public static async Task<Friend> AcceptedAsync(
        FriendsCommandHost host,
        Caller? caller,
        string codeHash,
        string name,
        BrainPublicKeys? publicKeys,
        string? relayHint,
        string? avatarUrl = null)
    {
        var (account, brain) = await FriendRelay.Require(
            caller,
            FriendsDefaults.TypeName,
            host.Owners,
            host.ResolveFriendAccountAsync,
            allowVerifiedRemoteHandshake: true,
            logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain)
        {
            throw PersonActs.Refused();
        }

        if (publicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(publicKeys);
        }

        var now = host.UtcNow();
        var state = host.GetState();
        var match = FriendsDomain.FindMatchingPendingCode(state.Pending, codeHash, now);
        if (match is null)
        {
            var refused = state.Refused + 1;
            using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
            {
                await host.StoreAsync(refused >= Code.MaxMisses
                    ? FriendsDomain.With(state, pending: [], refused: 0)
                    : FriendsDomain.With(state, refused: refused)).ConfigureAwait(true);
            }

            throw PersonActs.Refused();
        }

        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var latest = host.GetState();
        var remaining = latest.Pending.Where(pending => pending != match && pending.ExpiresAt > now).ToArray();
        var redeemerName = !string.IsNullOrWhiteSpace(name) ? name : account;
        var normalizedHint = string.IsNullOrWhiteSpace(relayHint) ? null : relayHint.Trim();
        var normalizedAvatar = string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim();
        var added = new Friend(new AccountId(account), brain, redeemerName, now, publicKeys, normalizedHint, normalizedAvatar);

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(latest, pending: remaining, refused: 0, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added)),
                [new FriendAdded(added.Account), new FriendsChanged("redeem", added.Account.Value)]).ConfigureAwait(true);
        }

        if (publicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
            {
                await keyDir.PinForAsync(host.OwnBrain, brain, publicKeys).ConfigureAwait(true);
            }
        }

        await host.Book.Spend(match.Hash).ConfigureAwait(true);
        if (match.CloudCodeHash is not null && host.TryGetRelayClient() is { } relay)
        {
            try
            {
                await relay.RevokeFriendCodeAsync(match.CloudCodeHash).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                host.Logger.LogDebug(error, "Best-effort cloud friend-code consume after acceptance failed for brain '{Brain}'.", host.OwnBrain.Value);
            }
        }

        string myName;
        string? myAvatar;
        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            var mine = await host.ReadProfileAsync().ConfigureAwait(true);
            myName = !string.IsNullOrWhiteSpace(mine.DisplayName) ? mine.DisplayName
                : !string.IsNullOrWhiteSpace(mine.Handle) ? mine.Handle : host.OwnBrain.Value;
            myAvatar = string.IsNullOrWhiteSpace(mine.AvatarUrl) ? null : mine.AvatarUrl.Trim();
        }

        var myAccount = await host.Owners.OwnerAccount(host.OwnBrain).ConfigureAwait(true) ?? host.OwnBrain.Value;
        return new Friend(new AccountId(myAccount), host.OwnBrain, myName, now, myPublicKeys, host.ResolveRelayHint(), myAvatar);
    }

    public static async Task UnfriendAsync(FriendsCommandHost host, AccountId friend)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friend.Value);
        var state = host.GetState();
        var existing = (state.Friends ?? []).FirstOrDefault(row => row.Account == friend);
        if (existing is null)
        {
            return;
        }

        await host.SaveAsync(
            FriendsDomain.With(state, friends: [.. (state.Friends ?? []).Where(row => row.Account != friend)]),
            [new FriendRemoved(friend), new FriendsChanged("unfriend", friend.Value)]).ConfigureAwait(true);
        await host.Offers.RevokeAll(friend.Value).ConfigureAwait(true);

        try
        {
            await host.OfferedPeerFriends(existing.Brain).Unfriended().ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException refused)
        {
            host.Logger.LogDebug(refused, "Peer brain '{PeerBrain}' refused the unfriend notice.", existing.Brain.Value);
        }
    }

    public static async Task UnfriendedAsync(FriendsCommandHost host, Caller? caller)
    {
        var (account, brain) = await FriendRelay.Require(
            caller,
            FriendsDefaults.TypeName,
            host.Owners,
            host.ResolveFriendAccountAsync,
            logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain)
        {
            throw PersonActs.Refused();
        }

        var target = new AccountId(account);
        using var module = FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain);
        var state = host.GetState();
        if ((state.Friends ?? []).Any(row => row.Account == target))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, friends: [.. (state.Friends ?? []).Where(row => row.Account != target)]),
                [new FriendRemoved(target), new FriendsChanged("unfriend", target.Value)]).ConfigureAwait(true);
        }

        await host.Offers.RevokeAll(account).ConfigureAwait(true);
    }

    public static async Task<FriendRequest> SendFriendRequestAsync(
        FriendsCommandHost host,
        string owner,
        string targetHandle,
        string? note)
    {
        var normalized = FriendsDomain.ValidateHandle(targetHandle, nameof(targetHandle));
        var resolvedBrainId = await host.ResolveHandleBrainAsync(normalized).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(resolvedBrainId))
        {
            throw new KeyNotFoundException($"Handle '@{normalized}' was not found.");
        }

        var targetBrain = new BrainId(resolvedBrainId);
        if (targetBrain == host.OwnBrain)
        {
            throw new InvalidOperationException("You cannot send a friend request to yourself.");
        }

        var state = host.GetState();
        if ((state.Friends ?? []).Any(f => f.Brain == targetBrain))
        {
            throw new InvalidOperationException($"@{normalized} is already in your friends list.");
        }

        var now = host.UtcNow();
        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myHandle = !string.IsNullOrWhiteSpace(me.Handle) ? IHandleDirectory.Normalize(me.Handle) : owner;
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName
            : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var myRelayHint = host.ResolveRelayHint();
        var targetAccount = await host.Owners.OwnerAccount(targetBrain).ConfigureAwait(true) ?? targetBrain.Value;
        var requestId = Guid.NewGuid().ToString("N");
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        string? signatureBase64 = null;
        if (host.Services.GetService<IBrainKeySigner>() is { } signer)
        {
            var payload = FriendsDomain.FriendRequestPayloadBytes(requestId, host.OwnBrain, targetBrain, now);
            var sig = await signer.SignDataAsync(host.OwnBrain, payload).ConfigureAwait(true);
            signatureBase64 = Convert.ToBase64String(sig);
        }

        var request = new FriendRequest(
            RequestId: requestId,
            FromAccount: new AccountId(owner),
            FromBrain: host.OwnBrain,
            FromHandle: myHandle,
            FromName: myName,
            ToAccount: new AccountId(targetAccount),
            ToBrain: targetBrain,
            ToHandle: normalized,
            CreatedAt: now,
            Status: FriendRequestStatus.Pending,
            Note: cleanNote,
            FromPublicKeys: myPublicKeys,
            FromRelayHint: myRelayHint,
            SignatureBase64: signatureBase64,
            FromAvatarUrl: myAvatar);

        await host.OfferedPeerFriends(targetBrain).ReceiveFriendRequest(request).ConfigureAwait(true);

        var latest = host.GetState();
        var remaining = (latest.OutgoingRequests ?? [])
            .Where(r => !(r.ToBrain == targetBrain && r.Status == FriendRequestStatus.Pending))
            .ToList();
        remaining.Add(request);

        await host.SaveAsync(
            FriendsDomain.With(latest, outgoingRequests: [.. remaining]),
            [new FriendsChanged("request-sent", request.RequestId)]).ConfigureAwait(true);
        return request;
    }

    public static async Task ReceiveFriendRequestAsync(
        FriendsCommandHost host,
        Caller? caller,
        FriendRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (account, brain) = await FriendRelay.Require(
            caller,
            FriendsDefaults.TypeName,
            host.Owners,
            host.ResolveFriendAccountAsync,
            allowVerifiedRemoteHandshake: true,
            logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain || request.FromBrain != brain || request.ToBrain != host.OwnBrain)
        {
            throw PersonActs.Refused();
        }

        if (request.FromPublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(request.FromPublicKeys);
            if (!string.IsNullOrWhiteSpace(request.SignatureBase64))
            {
                FriendsDomain.VerifyFriendRequestSignature(request, request.FromPublicKeys);
            }
        }

        var normalizedRequest = request with
        {
            FromAccount = new AccountId(account),
            Status = FriendRequestStatus.Pending,
        };

        var state = host.GetState();
        var remaining = (state.IncomingRequests ?? [])
            .Where(r => !string.Equals(r.RequestId, normalizedRequest.RequestId, StringComparison.Ordinal)
                && !(r.FromBrain == brain && r.Status == FriendRequestStatus.Pending))
            .ToList();
        remaining.Add(normalizedRequest);

        // Do NOT pin FromPublicKeys on unsolicited receive; peer keys are pinned only upon mutual acceptance.
        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, incomingRequests: [.. remaining]),
                [
                    new FriendRequestReceived(normalizedRequest.RequestId, normalizedRequest.FromAccount, normalizedRequest.FromHandle),
                    new FriendsChanged("request-received", normalizedRequest.RequestId),
                ]).ConfigureAwait(true);
        }
    }

    public static async Task<Friend> AcceptFriendRequestAsync(
        FriendsCommandHost host,
        string owner,
        string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var state = host.GetState();
        var existing = (state.IncomingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal)
            && r.Status == FriendRequestStatus.Pending);
        if (existing is null)
        {
            throw new KeyNotFoundException($"Pending friend request '{requestId}' was not found.");
        }

        if (existing.FromPublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(existing.FromPublicKeys);
        }

        var now = host.UtcNow();
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName
            : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        var myRelayHint = host.ResolveRelayHint();
        var accepterCard = new Friend(new AccountId(owner), host.OwnBrain, myName, now, myPublicKeys, myRelayHint, myAvatar);

        var addedName = !string.IsNullOrWhiteSpace(existing.FromName) ? existing.FromName
            : !string.IsNullOrWhiteSpace(existing.FromHandle) ? existing.FromHandle : existing.FromAccount.Value;
        var addedAvatar = string.IsNullOrWhiteSpace(existing.FromAvatarUrl) ? null : existing.FromAvatarUrl.Trim();
        var added = new Friend(existing.FromAccount, existing.FromBrain, addedName, now, existing.FromPublicKeys, existing.FromRelayHint, addedAvatar);

        var latest = host.GetState();
        var nextIncoming = (latest.IncomingRequests ?? [])
            .Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal)
                ? r with { Status = FriendRequestStatus.Accepted }
                : r)
            .ToArray();

        await host.SaveAsync(
            FriendsDomain.With(latest, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added), incomingRequests: nextIncoming),
            [new FriendAdded(added.Account), new FriendsChanged("request-accepted", existing.RequestId)]).ConfigureAwait(true);

        if (added.PublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            await keyDir.PinForAsync(host.OwnBrain, added.Brain, added.PublicKeys).ConfigureAwait(true);
        }

        await host.OfferedPeerFriends(existing.FromBrain)
            .FriendRequestAccepted(existing.RequestId, accepterCard)
            .ConfigureAwait(true);

        return added;
    }

    public static async Task FriendRequestAcceptedAsync(
        FriendsCommandHost host,
        Caller? caller,
        string requestId,
        Friend accepter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(accepter);

        var (account, brain) = await FriendRelay.Require(
            caller,
            FriendsDefaults.TypeName,
            host.Owners,
            host.ResolveFriendAccountAsync,
            allowVerifiedRemoteHandshake: true,
            logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain || accepter.Brain != brain)
        {
            throw PersonActs.Refused();
        }

        var state = host.GetState();
        var outgoing = (state.OutgoingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal)
            && r.ToBrain == brain
            && r.Status == FriendRequestStatus.Pending);
        if (outgoing is null)
        {
            throw PersonActs.Refused();
        }

        if (accepter.PublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(accepter.PublicKeys);
        }

        var now = host.UtcNow();
        var friendName = !string.IsNullOrWhiteSpace(accepter.Name) ? accepter.Name : account;
        var friendAvatar = string.IsNullOrWhiteSpace(accepter.AvatarUrl) ? null : accepter.AvatarUrl.Trim();
        var added = new Friend(new AccountId(account), brain, friendName, now, accepter.PublicKeys, accepter.RelayHint, friendAvatar);
        var nextOutgoing = (state.OutgoingRequests ?? [])
            .Select(r => string.Equals(r.RequestId, outgoing.RequestId, StringComparison.Ordinal)
                ? r with { Status = FriendRequestStatus.Accepted }
                : r)
            .ToArray();

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, friends: FriendsDomain.UpsertFriend(state.Friends ?? [], added), outgoingRequests: nextOutgoing),
                [new FriendAdded(added.Account), new FriendsChanged("request-accepted", outgoing.RequestId)]).ConfigureAwait(true);
        }

        if (added.PublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
            {
                await keyDir.PinForAsync(host.OwnBrain, brain, added.PublicKeys).ConfigureAwait(true);
            }
        }
    }

    public static async Task DeclineFriendRequestAsync(FriendsCommandHost host, string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var state = host.GetState();
        var existing = (state.IncomingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal)
            && r.Status == FriendRequestStatus.Pending);
        if (existing is null)
        {
            return;
        }

        var nextIncoming = (state.IncomingRequests ?? [])
            .Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal)
                ? r with { Status = FriendRequestStatus.Declined }
                : r)
            .ToArray();

        await host.SaveAsync(
            FriendsDomain.With(state, incomingRequests: nextIncoming),
            [new FriendsChanged("request-declined", existing.RequestId)]).ConfigureAwait(true);

        try
        {
            await host.OfferedPeerFriends(existing.FromBrain)
                .FriendRequestDeclined(existing.RequestId)
                .ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Best-effort decline notification failed for request '{RequestId}'.", existing.RequestId);
        }
    }

    public static async Task FriendRequestDeclinedAsync(
        FriendsCommandHost host,
        Caller? caller,
        string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var (_, brain) = await FriendRelay.Require(
            caller,
            FriendsDefaults.TypeName,
            host.Owners,
            host.ResolveFriendAccountAsync,
            allowVerifiedRemoteHandshake: true,
            logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain)
        {
            throw PersonActs.Refused();
        }

        var trimmedId = requestId.Trim();
        var state = host.GetState();
        var nextOutgoing = (state.OutgoingRequests ?? [])
            .Select(r => string.Equals(r.RequestId, trimmedId, StringComparison.Ordinal) && r.ToBrain == brain
                ? r with { Status = FriendRequestStatus.Declined }
                : r)
            .ToArray();

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, outgoingRequests: nextOutgoing),
                [new FriendsChanged("request-declined", trimmedId)]).ConfigureAwait(true);
        }
    }

    public static async Task CancelFriendRequestAsync(FriendsCommandHost host, string requestId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var state = host.GetState();
        var existing = (state.OutgoingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal)
            && r.Status == FriendRequestStatus.Pending);
        if (existing is null)
        {
            return;
        }

        var nextOutgoing = (state.OutgoingRequests ?? [])
            .Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal)
                ? r with { Status = FriendRequestStatus.Cancelled }
                : r)
            .ToArray();

        await host.SaveAsync(
            FriendsDomain.With(state, outgoingRequests: nextOutgoing),
            [new FriendsChanged("request-cancelled", existing.RequestId)]).ConfigureAwait(true);
    }
}
