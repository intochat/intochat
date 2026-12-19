using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Codes;
using IntoChat.OS.Modules.Identity.Contracts.Keys;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class FriendsCommandService
{
    private static async Task<PendingFriendCode> MatchOrRecordRefusalAsync(FriendsCommandHost host, string codeHash, DateTimeOffset now)
    {
        var state = host.GetState();
        var match = FriendsDomain.FindMatchingPendingCode(state.Pending, codeHash, now);
        if (match is not null) { return match; }

        var refused = state.Refused + 1;
        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.StoreAsync(refused >= Code.MaxMisses ? FriendsDomain.With(state, pending: [], refused: 0) : FriendsDomain.With(state, refused: refused)).ConfigureAwait(true);
        }
        throw PersonActs.Refused();
    }

    private static async Task<Friend> PersistAcceptedFriendAsync(
        FriendsCommandHost host, string account, BrainId brain, PendingFriendCode match,
        string name, BrainPublicKeys? publicKeys, string? relayHint, string? avatarUrl, DateTimeOffset now)
    {
        var latest = host.GetState();
        var remaining = latest.Pending.Where(pending => pending != match && pending.ExpiresAt > now).ToArray();
        var added = new Friend(
            new AccountId(account), brain, !string.IsNullOrWhiteSpace(name) ? name : account, now, publicKeys,
            string.IsNullOrWhiteSpace(relayHint) ? null : relayHint.Trim(),
            string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim());

        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            await host.SaveAsync(
                FriendsDomain.With(latest, pending: remaining, refused: 0, friends: FriendsDomain.UpsertFriend(latest.Friends ?? [], added)),
                [new FriendAdded(added.Account), new FriendsChanged("redeem", added.Account.Value)]).ConfigureAwait(true);
            if (publicKeys is not null && host.Services.GetService<IBrainKeyDirectory>() is { } keyDir)
            {
                await keyDir.PinForAsync(host.OwnBrain, brain, publicKeys).ConfigureAwait(true);
            }
        }
        return added;
    }

    private static async Task ConsumeAcceptedCodeAsync(FriendsCommandHost host, PendingFriendCode match)
    {
        await host.Book.Spend(match.Hash).ConfigureAwait(true);
        if (match.CloudCodeHash is null || host.TryGetRelayClient() is not { } relay) { return; }
        try { await relay.RevokeFriendCodeAsync(match.CloudCodeHash).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogCloudConsumeFailed(host.Logger, error, host.OwnBrain.Value); }
    }

    private static async Task<Friend> BuildOwnCardAsync(FriendsCommandHost host, BrainPublicKeys myPublicKeys, DateTimeOffset now)
    {
        string myName;
        string? myAvatar;
        using (FriendsModuleAuthority.AsFriendsModule(host.Services, host.OwnBrain))
        {
            var mine = await host.ReadProfileAsync().ConfigureAwait(true);
            myName = !string.IsNullOrWhiteSpace(mine.DisplayName) ? mine.DisplayName : !string.IsNullOrWhiteSpace(mine.Handle) ? mine.Handle : host.OwnBrain.Value;
            myAvatar = string.IsNullOrWhiteSpace(mine.AvatarUrl) ? null : mine.AvatarUrl.Trim();
        }
        var myAccount = await host.Owners.OwnerAccount(host.OwnBrain).ConfigureAwait(true) ?? host.OwnBrain.Value;
        return new Friend(new AccountId(myAccount), host.OwnBrain, myName, now, myPublicKeys, host.ResolveRelayHint(), myAvatar);
    }

    private static async Task<Exception> RecordMissAsync(FriendsCommandHost host, FriendsRecord state, int misses, DateTimeOffset missesSince)
    {
        await host.StoreAsync(FriendsDomain.With(state, misses: misses + 1, missesSince: missesSince)).ConfigureAwait(true);
        return PersonActs.Refused();
    }

    private static async Task<(string MyName, string? MyAvatar, BrainPublicKeys Keys, string? RelayHint)> ReadSelfIdentityAsync(FriendsCommandHost host, string owner)
    {
        var me = await host.ReadProfileAsync().ConfigureAwait(true);
        var myName = !string.IsNullOrWhiteSpace(me.DisplayName) ? me.DisplayName : !string.IsNullOrWhiteSpace(me.Handle) ? me.Handle : owner;
        var myAvatar = string.IsNullOrWhiteSpace(me.AvatarUrl) ? null : me.AvatarUrl.Trim();
        return (myName, myAvatar, await host.EnsurePublicKeysAsync().ConfigureAwait(true), host.ResolveRelayHint());
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort cloud friend-code consume after acceptance failed for brain '{Brain}'.")]
    private static partial void LogCloudConsumeFailed(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Peer brain '{PeerBrain}' refused the unfriend notice.")]
    private static partial void LogPeerUnfriendRefused(ILogger logger, Exception error, string peerBrain);
}
