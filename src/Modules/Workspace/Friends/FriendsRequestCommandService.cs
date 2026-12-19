using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class FriendsRequestCommandService
{
    public static async Task<FriendRequest> SendFriendRequestAsync(
        FriendsCommandHost host, string owner, string targetHandle, string? note)
    {
        var normalized = FriendsDomain.ValidateHandle(targetHandle, nameof(targetHandle));
        var resolvedBrainId = await host.ResolveHandleBrainAsync(normalized).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(resolvedBrainId)) { throw new KeyNotFoundException($"Handle '@{normalized}' was not found."); }
        var targetBrain = new BrainId(resolvedBrainId);
        if (targetBrain == host.OwnBrain) { throw new InvalidOperationException("You cannot send a friend request to yourself."); }
        if ((host.GetState().Friends ?? []).Any(f => f.Brain == targetBrain)) { throw new InvalidOperationException($"@{normalized} is already in your friends list."); }

        var request = await BuildSignedRequestAsync(host, owner, targetBrain, normalized, note).ConfigureAwait(true);
        await host.OfferedPeerFriends(targetBrain).ReceiveFriendRequest(request).ConfigureAwait(true);

        var latest = host.GetState();
        var remaining = (latest.OutgoingRequests ?? []).Where(r => !(r.ToBrain == targetBrain && r.Status == FriendRequestStatus.Pending)).Append(request).ToArray();
        await host.SaveAsync(FriendsDomain.With(latest, outgoingRequests: remaining), [new FriendsChanged("request-sent", request.RequestId)]).ConfigureAwait(true);
        return request;
    }

    public static async Task ReceiveFriendRequestAsync(FriendsCommandHost host, Caller? caller, FriendRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (account, brain) = await FriendRelay.Require(
            caller, FriendsDefaults.TypeName, host.Owners, host.ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain || request.FromBrain != brain || request.ToBrain != host.OwnBrain) { throw PersonActs.Refused(); }
        if (request.FromPublicKeys is not null)
        {
            BrainPublicKeyValidation.ValidateNistP256(request.FromPublicKeys);
            if (!string.IsNullOrWhiteSpace(request.SignatureBase64)) { FriendsDomain.VerifyFriendRequestSignature(request, request.FromPublicKeys); }
        }

        var normalizedRequest = request with { FromAccount = new AccountId(account), Status = FriendRequestStatus.Pending };
        var state = host.GetState();
        var remaining = (state.IncomingRequests ?? [])
            .Where(r => !string.Equals(r.RequestId, normalizedRequest.RequestId, StringComparison.Ordinal)
                && !(r.FromBrain == brain && r.Status == FriendRequestStatus.Pending))
            .Append(normalizedRequest).ToArray();

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(state, incomingRequests: remaining),
                [new FriendRequestReceived(normalizedRequest.RequestId, normalizedRequest.FromAccount, normalizedRequest.FromHandle), new FriendsChanged("request-received", normalizedRequest.RequestId)]).ConfigureAwait(true);
        }
    }

    public static async Task<Friend> AcceptFriendRequestAsync(FriendsCommandHost host, string owner, string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var existing = (host.GetState().IncomingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal) && r.Status == FriendRequestStatus.Pending)
            ?? throw new KeyNotFoundException($"Pending friend request '{requestId}' was not found.");
        if (existing.FromPublicKeys is not null) { BrainPublicKeyValidation.ValidateNistP256(existing.FromPublicKeys); }

        var now = host.UtcNow();
        var (myName, myAvatar, myPublicKeys, myRelayHint) = await ReadProfileIdentityAsync(host, owner).ConfigureAwait(true);
        var accepterCard = new Friend(new AccountId(owner), host.OwnBrain, myName, now, myPublicKeys, myRelayHint, myAvatar);
        var addedName = !string.IsNullOrWhiteSpace(existing.FromName) ? existing.FromName : !string.IsNullOrWhiteSpace(existing.FromHandle) ? existing.FromHandle : existing.FromAccount.Value;
        var added = new Friend(existing.FromAccount, existing.FromBrain, addedName, now, existing.FromPublicKeys, existing.FromRelayHint,
            string.IsNullOrWhiteSpace(existing.FromAvatarUrl) ? null : existing.FromAvatarUrl.Trim());

        var latest = host.GetState();
        var nextIncoming = (latest.IncomingRequests ?? []).Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal) ? r with { Status = FriendRequestStatus.Accepted } : r).ToArray();
        await host.SaveAsync(FriendsDomain.With(latest, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added), incomingRequests: nextIncoming),
            [new FriendAdded(added.Account), new FriendsChanged("request-accepted", existing.RequestId)]).ConfigureAwait(true);
        if (added.PublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
        {
            await keyDir.PinForAsync(host.OwnBrain, added.Brain, added.PublicKeys).ConfigureAwait(true);
        }
        await host.OfferedPeerFriends(existing.FromBrain).FriendRequestAccepted(existing.RequestId, accepterCard).ConfigureAwait(true);
        return added;
    }

    public static async Task FriendRequestAcceptedAsync(FriendsCommandHost host, Caller? caller, string requestId, Friend accepter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(accepter);
        var (account, brain) = await FriendRelay.Require(
            caller, FriendsDefaults.TypeName, host.Owners, host.ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain || accepter.Brain != brain) { throw PersonActs.Refused(); }

        var state = host.GetState();
        var outgoing = (state.OutgoingRequests ?? []).FirstOrDefault(r =>
            string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal) && r.ToBrain == brain && r.Status == FriendRequestStatus.Pending)
            ?? throw PersonActs.Refused();
        if (accepter.PublicKeys is not null) { BrainPublicKeyValidation.ValidateNistP256(accepter.PublicKeys); }

        var added = new Friend(new AccountId(account), brain, !string.IsNullOrWhiteSpace(accepter.Name) ? accepter.Name : account,
            host.UtcNow(), accepter.PublicKeys, accepter.RelayHint, string.IsNullOrWhiteSpace(accepter.AvatarUrl) ? null : accepter.AvatarUrl.Trim());
        var nextOutgoing = (state.OutgoingRequests ?? []).Select(r => string.Equals(r.RequestId, outgoing.RequestId, StringComparison.Ordinal) ? r with { Status = FriendRequestStatus.Accepted } : r).ToArray();

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(FriendsDomain.With(state, friends: FriendsDomain.UpsertFriend(state.Friends ?? [], added), outgoingRequests: nextOutgoing),
                [new FriendAdded(added.Account), new FriendsChanged("request-accepted", outgoing.RequestId)]).ConfigureAwait(true);
            if (added.PublicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
            {
                await keyDir.PinForAsync(host.OwnBrain, brain, added.PublicKeys).ConfigureAwait(true);
            }
        }
    }

    public static async Task DeclineFriendRequestAsync(FriendsCommandHost host, string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var state = host.GetState();
        var existing = (state.IncomingRequests ?? []).FirstOrDefault(r => string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal) && r.Status == FriendRequestStatus.Pending);
        if (existing is null) { return; }

        var nextIncoming = (state.IncomingRequests ?? []).Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal) ? r with { Status = FriendRequestStatus.Declined } : r).ToArray();
        await host.SaveAsync(FriendsDomain.With(state, incomingRequests: nextIncoming), [new FriendsChanged("request-declined", existing.RequestId)]).ConfigureAwait(true);
        try { await host.OfferedPeerFriends(existing.FromBrain).FriendRequestDeclined(existing.RequestId).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogDeclineNotifyFailed(host.Logger, error, existing.RequestId); }
    }

    public static async Task FriendRequestDeclinedAsync(FriendsCommandHost host, Caller? caller, string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var (_, brain) = await FriendRelay.Require(
            caller, FriendsDefaults.TypeName, host.Owners, host.ResolveFriendAccountAsync, allowVerifiedRemoteHandshake: true, logger: host.Logger).ConfigureAwait(true);
        if (brain == host.OwnBrain) { throw PersonActs.Refused(); }

        var trimmedId = requestId.Trim();
        var state = host.GetState();
        var nextOutgoing = (state.OutgoingRequests ?? []).Select(r =>
            string.Equals(r.RequestId, trimmedId, StringComparison.Ordinal) && r.ToBrain == brain ? r with { Status = FriendRequestStatus.Declined } : r).ToArray();
        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(FriendsDomain.With(state, outgoingRequests: nextOutgoing), [new FriendsChanged("request-declined", trimmedId)]).ConfigureAwait(true);
        }
    }

    public static async Task CancelFriendRequestAsync(FriendsCommandHost host, string requestId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var state = host.GetState();
        var existing = (state.OutgoingRequests ?? []).FirstOrDefault(r => string.Equals(r.RequestId, requestId.Trim(), StringComparison.Ordinal) && r.Status == FriendRequestStatus.Pending);
        if (existing is null) { return; }

        var nextOutgoing = (state.OutgoingRequests ?? []).Select(r => string.Equals(r.RequestId, existing.RequestId, StringComparison.Ordinal) ? r with { Status = FriendRequestStatus.Cancelled } : r).ToArray();
        await host.SaveAsync(FriendsDomain.With(state, outgoingRequests: nextOutgoing), [new FriendsChanged("request-cancelled", existing.RequestId)]).ConfigureAwait(true);
    }

    private static async Task<FriendRequest> BuildSignedRequestAsync(
        FriendsCommandHost host, string owner, BrainId targetBrain, string normalizedHandle, string? note)
    {
        var now = host.UtcNow();
        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myHandle = !string.IsNullOrWhiteSpace(me.Handle) ? IHandleDirectory.Normalize(me.Handle) : owner;
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var targetAccount = await host.Owners.OwnerAccount(targetBrain).ConfigureAwait(true) ?? targetBrain.Value;
        var requestId = Guid.NewGuid().ToString("N");
        string? signatureBase64 = null;
        if (host.Services.GetService<IBrainKeySigner>() is { } signer)
        {
            var sig = await signer.SignDataAsync(host.OwnBrain, FriendsDomain.FriendRequestPayloadBytes(requestId, host.OwnBrain, targetBrain, now)).ConfigureAwait(true);
            signatureBase64 = Convert.ToBase64String(sig);
        }

        return new FriendRequest(
            requestId, new AccountId(owner), host.OwnBrain, myHandle, myName, new AccountId(targetAccount),
            targetBrain, normalizedHandle, now, FriendRequestStatus.Pending,
            string.IsNullOrWhiteSpace(note) ? null : note.Trim(), myPublicKeys, host.ResolveRelayHint(), signatureBase64, myAvatar);
    }

    private static async Task<(string MyName, string? MyAvatar, BrainPublicKeys Keys, string? RelayHint)> ReadProfileIdentityAsync(
        FriendsCommandHost host, string owner)
    {
        var myPublicKeys = await host.EnsurePublicKeysAsync().ConfigureAwait(true);
        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        return (myName, myAvatar, myPublicKeys, host.ResolveRelayHint());
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort decline notification failed for request '{RequestId}'.")]
    private static partial void LogDeclineNotifyFailed(ILogger logger, Exception error, string requestId);
}
